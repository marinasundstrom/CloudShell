using CloudShell.Abstractions.ControlPlane;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using System.Data;
using System.Data.Common;

namespace CloudShell.ControlPlane.Hosting;

// One physical session owns the lock across both event commits and script execution.
// Keep the pending record durable without holding a database transaction during external work.
internal sealed class SqlServerAssignmentJournal : IAssignmentJournal
{
    private readonly SqlConnection db;
    private readonly string resource;
    public PreparationHistory History { get; }

    internal SqlServerAssignmentJournal(IConfigurationSection options, string owner, int timeout)
    {
        if (!string.Equals(options["Provider"], "SqlServer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(options["ConnectionString"]))
            throw new InvalidOperationException("Lifecycle coordination requires SqlServer and a connection string.");

        resource = "CloudShell.Lifecycle/" + owner;
        try
        {
            var settings = new SqlConnectionStringBuilder(options["ConnectionString"])
            {
                Pooling = false,
                ConnectRetryCount = 0,
                Enlist = false
            };
            if (string.IsNullOrWhiteSpace(settings.InitialCatalog) || string.IsNullOrWhiteSpace(settings.DataSource))
                throw new ArgumentException();
            db = new SqlConnection(settings.ConnectionString);
            db.Open();
            History = new(db, resource);
            using var command = db.CreateCommand();
            command.CommandTimeout = 2 * timeout + 20;
            command.CommandText = """
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive',
                    @LockOwner = 'Session', @LockTimeout = @wait;
                SELECT @result;
                """;
            command.Parameters.Add("@resource", SqlDbType.NVarChar, 255).Value = resource;
            command.Parameters.Add("@wait", SqlDbType.Int).Value = (2 * timeout + 10) * 1000;
            if (command.ExecuteScalar() is not int result || result < 0)
                throw new InvalidOperationException();
        }
        catch (Exception error) when (error is SqlException or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            db?.Dispose();
            throw Unavailable();
        }
    }

    public void Dispose() => db.Dispose();

    public LifecycleEvent? Read(AssignmentEventKind kind, string scope, bool hasHandler)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT EventId, CreatedUtc, CompletedUtc, HasHandler FROM dbo.CloudShellLifecycleAssignments
            WHERE ScopeKey = @scope AND EventKind = @kind
            """;
        command.Parameters.Add("@scope", SqlDbType.VarChar, 160).Value = scope;
        command.Parameters.Add("@kind", SqlDbType.VarChar, 32).Value = kind.ToString();
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;
        DateTimeOffset Utc(int index) => new(reader.GetDateTime(index), TimeSpan.Zero);
        return new(reader.GetGuid(0), kind.ToString(), Utc(1), reader.IsDBNull(2) ? null : Utc(2),
            hasHandler && reader.IsDBNull(2) && reader.GetBoolean(3));
    }

    public bool Apply(AssignmentEventKind kind, string scope, Func<AssignmentEvent, ScriptResult>? deliver, AssignmentRetry? retry = null)
    {
        var pending = Execute("""
            IF @register = 1 AND NOT EXISTS (SELECT 1 FROM dbo.CloudShellLifecycleAssignments WHERE ScopeKey = @scope)
                INSERT dbo.CloudShellLifecycleAssignments (ScopeKey, EventKind, HasHandler, CompletedUtc)
                VALUES (@scope, @kind, @handler, CASE WHEN @handler = 0 THEN SYSUTCDATETIME() END);
            SELECT CASE WHEN CompletedUtc IS NULL THEN EventId END
            FROM dbo.CloudShellLifecycleAssignments
            WHERE ScopeKey = @scope AND EventKind = @kind AND HasHandler = @handler;
            """);
        if (pending is DBNull || retry is not null && !retry.EventId.Equals(pending)) return false;
        if (pending is not Guid id || deliver is null)
            throw new InvalidOperationException($"Inconsistent lifecycle handler configuration for {kind}.");

        if (retry is not null && !retry.Authorized()) return false;
        var key = id.ToString("N");
        History.Run(scope, key, kind == AssignmentEventKind.TenantCreated ? "tenant" : "environment",
            retry is not null ? PreparationTrigger.Retry : PreparationTrigger.Registration,
            attempt => deliver(new(kind, key, scope, attempt)), transaction =>
            {
                if (Execute("""
                    UPDATE dbo.CloudShellLifecycleAssignments SET CompletedUtc = SYSUTCDATETIME()
                    WHERE ScopeKey = @scope AND EventId = @id AND CompletedUtc IS NULL;
                    SELECT @@ROWCOUNT;
                    """, id, transaction) is not 1)
                    throw Unavailable();
            }, retry?.Audit);
        return true;

        object? Execute(string sql, Guid? eventId = null, DbTransaction? transaction = null)
        {
            try
            {
                using var command = db.CreateCommand();
                command.Transaction = (SqlTransaction?)transaction;
                command.CommandText = """
                    IF ISNULL(APPLOCK_MODE('public', @resource, 'Session'), 'NoLock') <> 'Exclusive'
                        THROW 51000, 'Missing lifecycle lock.', 1;
                    """ + Environment.NewLine + sql;
                command.Parameters.Add("@resource", SqlDbType.NVarChar, 255).Value = resource;
                command.Parameters.Add("@scope", SqlDbType.VarChar, 160).Value = scope;
                command.Parameters.Add("@kind", SqlDbType.VarChar, 32).Value = kind.ToString();
                command.Parameters.Add("@register", SqlDbType.Bit).Value = retry is null;
                command.Parameters.Add("@handler", SqlDbType.Bit).Value = deliver is not null;
                if (eventId.HasValue) command.Parameters.Add("@id", SqlDbType.UniqueIdentifier).Value = eventId.Value;
                return command.ExecuteScalar();
            }
            catch (Exception error) when (error is SqlException or InvalidOperationException)
            {
                throw Unavailable();
            }
        }
    }

    private static InvalidOperationException Unavailable() =>
        new("Shared lifecycle registration failed. Check the coordinator, schema, permissions and lock timeout.");
}
