using CloudShell.Abstractions.ControlPlane;
using Microsoft.Data.Sqlite;

namespace CloudShell.ControlPlane.Hosting;

internal enum AssignmentEventKind { TenantCreated, EnvironmentCreated }

internal sealed record AssignmentEvent(AssignmentEventKind Kind, string Id, string Partition, Guid AttemptId);

internal sealed record AssignmentRetry(Guid EventId, PreparationRetryAudit Audit, Func<bool> Authorized);

internal interface IAssignmentJournal : IDisposable
{
    PreparationHistory History { get; }
    LifecycleEvent? Read(AssignmentEventKind kind, string scope, bool hasHandler);
    bool Apply(AssignmentEventKind kind, string scope, Func<AssignmentEvent, ScriptResult>? deliver, AssignmentRetry? retry = null);
}

internal sealed record AssignmentLifecycle(string? Tenant, string? Environment, string? TenantPartition,
    string? Partition, Func<IAssignmentJournal> Open, Func<AssignmentEvent, ScriptResult>? TenantCreated,
    Func<AssignmentEvent, ScriptResult>? EnvironmentCreated)
{
    internal void Register()
    {
        using var journal = Open();
        if (TenantPartition is not null)
            journal.Apply(AssignmentEventKind.TenantCreated, TenantPartition, TenantCreated);
        if (Partition is not null)
            journal.Apply(AssignmentEventKind.EnvironmentCreated, Partition, EnvironmentCreated);
    }

    internal LifecycleEventReview Review()
    {
        using var journal = Open();
        var events = new List<LifecycleEvent>();
        var parent = TenantPartition is null ? null :
            journal.Read(AssignmentEventKind.TenantCreated, TenantPartition, TenantCreated is not null);
        if (parent is not null)
            events.Add(parent with { Attempts = journal.History.Read(TenantPartition!, parent.EventId.ToString("N"), "tenant") });
        var ready = TenantPartition is null || parent?.CompletedUtc is not null;
        if (journal.Read(AssignmentEventKind.EnvironmentCreated, Partition!, ready && EnvironmentCreated is not null) is { } child)
            events.Add(child with { Attempts = journal.History.Read(Partition!, child.EventId.ToString("N"), "environment") });
        return new(Tenant, Environment!, events)
        {
            TenantStartupAttempts = TenantPartition is null ? [] : journal.History.Read(Partition!, null, "tenant"),
            EnvironmentStartupAttempts = journal.History.Read(Partition!, null, "environment")
        };
    }

    internal bool Retry(AssignmentRetry retry)
    {
        var id = retry.EventId;
        using var journal = Open();
        if (TenantPartition is not null)
        {
            var parent = journal.Read(AssignmentEventKind.TenantCreated, TenantPartition, TenantCreated is not null);
            if (parent?.EventId == id)
                return parent.CanRetry && journal.Apply(AssignmentEventKind.TenantCreated, TenantPartition, TenantCreated, retry);
            if (parent?.CompletedUtc is null) return false;
        }
        var child = journal.Read(AssignmentEventKind.EnvironmentCreated, Partition!, EnvironmentCreated is not null);
        return child?.EventId == id && child.CanRetry &&
            journal.Apply(AssignmentEventKind.EnvironmentCreated, Partition!, EnvironmentCreated, retry);
    }
}

internal sealed class LocalAssignmentJournal : IAssignmentJournal
{
    private readonly SqliteConnection db;
    private readonly SqliteConnection gate;
    public PreparationHistory History { get; }


    internal LocalAssignmentJournal(string database, int timeout)
    {
        SqliteConnection Connect(string path) => new(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Pooling = false,
            DefaultTimeout = 2 * timeout + 10
        }.ToString());
        db = Connect(database);
        gate = Connect(database + ".lock");
        History = new(db);
        try
        {
            // The separate, non-pooled connection holds the writer lock across durable
            // attempt commits. Closing the connection releases it even on process exit.
            gate.Open();
            using var acquire = gate.CreateCommand();
            acquire.CommandText = "BEGIN IMMEDIATE";
            acquire.ExecuteNonQuery();
            db.Open();
            using var schema = db.CreateCommand();
            schema.CommandText = """
                CREATE TABLE IF NOT EXISTS assignments (
                    partition TEXT PRIMARY KEY, kind TEXT NOT NULL, event_id TEXT NOT NULL UNIQUE,
                    created_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, completed_utc TEXT
                );
                CREATE TABLE IF NOT EXISTS preparation_attempts (
                    AttemptSequence INTEGER PRIMARY KEY, AttemptId TEXT NOT NULL UNIQUE,
                    ScopeKey TEXT NOT NULL, EventKey TEXT NOT NULL, Phase TEXT NOT NULL,
                    TriggerKind TEXT NOT NULL, StartedUtc TEXT NOT NULL,
                    FinishedUtc TEXT, Outcome TEXT, ExitCode INTEGER
                );
                CREATE INDEX IF NOT EXISTS preparation_history
                    ON preparation_attempts(ScopeKey, EventKey, Phase, AttemptSequence);
                """;
            schema.ExecuteNonQuery();
            // The journal lock also serializes upgrades of existing local databases.
            schema.CommandText = "SELECT COUNT(*) FROM pragma_table_info('preparation_attempts') WHERE name = 'RetryActor'";
            if (schema.ExecuteScalar() is 0L)
            {
                using var upgrade = db.BeginTransaction();
                schema.Transaction = upgrade;
                schema.CommandText = """
                    ALTER TABLE preparation_attempts ADD COLUMN RetryActor TEXT;
                    ALTER TABLE preparation_attempts ADD COLUMN AuditEventId TEXT;
                    """;
                schema.ExecuteNonQuery();
                upgrade.Commit();
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        db.Dispose();
        gate.Dispose();
    }

    public LifecycleEvent? Read(AssignmentEventKind kind, string scope, bool hasHandler)
    {
        using var command = db.CreateCommand();
        command.CommandText = "SELECT event_id, created_utc, completed_utc FROM assignments WHERE partition = $scope AND kind = $kind";
        command.Parameters.AddWithValue("$scope", scope);
        command.Parameters.AddWithValue("$kind", kind.ToString());
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        DateTimeOffset Utc(int index) => new(reader.GetDateTime(index), TimeSpan.Zero);
        return new(Guid.ParseExact(reader.GetString(0), "N"), kind.ToString(), Utc(1),
            reader.IsDBNull(2) ? null : Utc(2), hasHandler && reader.IsDBNull(2));
    }

    public bool Apply(AssignmentEventKind kind, string scope, Func<AssignmentEvent, ScriptResult>? deliver, AssignmentRetry? retry = null)
    {
        if (retry is null) Insert(kind, scope, deliver is null);

        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$scope", scope);
        command.CommandText = "SELECT event_id FROM assignments WHERE partition = $scope AND completed_utc IS NULL";
        if (command.ExecuteScalar() is not string id || retry is not null && id != retry.EventId.ToString("N")) return false;
        if (deliver is null) throw new InvalidOperationException($"Pending {kind} requires a preparation script.");
        if (retry is not null && !retry.Authorized()) return false;
        History.Run(scope, id, kind == AssignmentEventKind.TenantCreated ? "tenant" : "environment",
            retry is not null ? PreparationTrigger.Retry : PreparationTrigger.Registration,
            attempt => deliver(new(kind, id, scope, attempt)), transaction =>
            {
                command.Transaction = (SqliteTransaction)transaction;
                command.CommandText = "UPDATE assignments SET completed_utc = CURRENT_TIMESTAMP WHERE partition = $scope AND event_id = $id AND completed_utc IS NULL";
                command.Parameters.AddWithValue("$id", id);
                if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("Assignment changed.");
            }, retry?.Audit);
        return true;
    }

    private void Insert(AssignmentEventKind kind, string scope, bool handled)
    {
        // Commit the event ID before external work so crash recovery reuses it.
        using var insert = db.CreateCommand();
        insert.CommandText = """
            INSERT INTO assignments(partition, kind, event_id, completed_utc)
            VALUES ($scope, $kind, lower(hex(randomblob(16))), CASE WHEN $handled THEN CURRENT_TIMESTAMP END)
            ON CONFLICT(partition) DO NOTHING
            """;
        insert.Parameters.AddWithValue("$scope", scope);
        insert.Parameters.AddWithValue("$kind", kind.ToString());
        insert.Parameters.AddWithValue("$handled", handled);
        insert.ExecuteNonQuery();
    }
}
