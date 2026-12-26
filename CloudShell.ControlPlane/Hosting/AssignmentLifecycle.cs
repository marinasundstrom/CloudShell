using Microsoft.Data.Sqlite;

namespace CloudShell.ControlPlane.Hosting;

internal enum AssignmentEventKind { TenantCreated, EnvironmentCreated }

internal sealed record AssignmentEvent(AssignmentEventKind Kind, string Id, string Partition);

// Registration is local to the administrator's state root. Each tenant has its
// own journal, shared by its environments. No dependency on the files mount.
internal static class AssignmentLifecycle
{
    internal static void Register(string database, string? tenantPartition, string? partition, int timeout,
        Action<AssignmentEvent>? tenantCreated, Action<AssignmentEvent>? environmentCreated)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database,
            Pooling = false,
            DefaultTimeout = timeout + 10
        }.ToString());
        db.Open();
        using var schema = db.CreateCommand();
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS assignments (
                partition TEXT PRIMARY KEY, kind TEXT NOT NULL, event_id TEXT NOT NULL UNIQUE,
                created_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP, completed_utc TEXT
            )
            """;
        schema.ExecuteNonQuery();

        if (tenantPartition is not null)
            Create(AssignmentEventKind.TenantCreated, tenantPartition, tenantCreated);
        if (partition is not null)
            Create(AssignmentEventKind.EnvironmentCreated, partition, environmentCreated);

        void Create(AssignmentEventKind kind, string scope, Action<AssignmentEvent>? deliver)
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
            insert.Parameters.AddWithValue("$handled", deliver is null);
            insert.ExecuteNonQuery();

            // Serialize delivery across concurrent hosts. Rollback leaves the event pending.
            using var transaction = db.BeginTransaction(deferred: false);
            using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.Parameters.AddWithValue("$scope", scope);
            command.CommandText = "SELECT event_id FROM assignments WHERE partition = $scope AND completed_utc IS NULL";
            if (command.ExecuteScalar() is string id)
            {
                if (deliver is null) throw new InvalidOperationException($"Pending {kind} requires a preparation script.");
                deliver(new(kind, id, scope));
                command.CommandText = "UPDATE assignments SET completed_utc = CURRENT_TIMESTAMP WHERE partition = $scope";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }
}
