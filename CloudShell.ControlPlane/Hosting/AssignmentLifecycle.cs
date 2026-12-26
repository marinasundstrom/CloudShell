using CloudShell.Abstractions.ControlPlane;
using Microsoft.Data.Sqlite;

namespace CloudShell.ControlPlane.Hosting;

internal enum AssignmentEventKind { TenantCreated, EnvironmentCreated }

internal sealed record AssignmentEvent(AssignmentEventKind Kind, string Id, string Partition);

internal interface IAssignmentJournal : IDisposable
{
    LifecycleEvent? Read(AssignmentEventKind kind, string scope, bool hasHandler);
    bool Apply(AssignmentEventKind kind, string scope, Action<AssignmentEvent>? deliver, Guid? retry = null);
}

internal sealed record AssignmentLifecycle(string? Tenant, string? Environment, string? TenantPartition,
    string? Partition, Func<IAssignmentJournal> Open, Action<AssignmentEvent>? TenantCreated,
    Action<AssignmentEvent>? EnvironmentCreated)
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
        if (parent is not null) events.Add(parent);
        var ready = TenantPartition is null || parent?.CompletedUtc is not null;
        if (journal.Read(AssignmentEventKind.EnvironmentCreated, Partition!, ready && EnvironmentCreated is not null) is { } child)
            events.Add(child);
        return new(Tenant, Environment!, events);
    }

    internal bool Retry(Guid id, Func<bool> authorized)
    {
        using var journal = Open();
        if (TenantPartition is not null)
        {
            var parent = journal.Read(AssignmentEventKind.TenantCreated, TenantPartition, TenantCreated is not null);
            if (parent?.EventId == id)
                return parent.CanRetry && journal.Apply(AssignmentEventKind.TenantCreated, TenantPartition, Guard(TenantCreated!), id);
            if (parent?.CompletedUtc is null) return false;
        }
        var child = journal.Read(AssignmentEventKind.EnvironmentCreated, Partition!, EnvironmentCreated is not null);
        return child?.EventId == id && child.CanRetry &&
            journal.Apply(AssignmentEventKind.EnvironmentCreated, Partition!, Guard(EnvironmentCreated!), id);

        Action<AssignmentEvent> Guard(Action<AssignmentEvent> handler) => e =>
        {
            if (!authorized()) throw new UnauthorizedAccessException();
            handler(e);
        };
    }
}

internal sealed class LocalAssignmentJournal : IAssignmentJournal
{
    private readonly SqliteConnection db;

    internal LocalAssignmentJournal(string database, int timeout)
    {
        db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Pooling = false,
            DefaultTimeout = timeout + 10
        }.ToString());
        try
        {
            db.Open();
            using var schema = db.CreateCommand();
            schema.CommandText = """
                CREATE TABLE IF NOT EXISTS assignments (
                    partition TEXT PRIMARY KEY, kind TEXT NOT NULL, event_id TEXT NOT NULL UNIQUE,
                    created_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, completed_utc TEXT
                )
                """;
            schema.ExecuteNonQuery();
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    public void Dispose() => db.Dispose();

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

    public bool Apply(AssignmentEventKind kind, string scope, Action<AssignmentEvent>? deliver, Guid? retry = null)
    {
        if (retry is null) Insert(kind, scope, deliver is null);

        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$scope", scope);
        command.CommandText = "SELECT event_id FROM assignments WHERE partition = $scope AND completed_utc IS NULL";
        if (command.ExecuteScalar() is not string id || retry.HasValue && id != retry.Value.ToString("N")) return false;
        if (deliver is null) throw new InvalidOperationException($"Pending {kind} requires a preparation script.");
        deliver(new(kind, id, scope));
        command.CommandText = "UPDATE assignments SET completed_utc = CURRENT_TIMESTAMP WHERE partition = $scope";
        command.ExecuteNonQuery();
        transaction.Commit();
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
