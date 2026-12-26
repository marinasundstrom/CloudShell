using CloudShell.Abstractions.ControlPlane;
using Microsoft.Data.Sqlite;
using System.Data.Common;

namespace CloudShell.ControlPlane.Hosting;

internal sealed record ScriptResult(PreparationOutcome Outcome, int? ExitCode = null);

// Store only controlled values. The journal owns the delivery lock for the entire invocation.
internal sealed class PreparationHistory(DbConnection db, string? resource = null)
{
    private readonly string table = db is SqliteConnection ? "preparation_attempts" : "dbo.CloudShellPreparationAttempts";
    private readonly string now = db is SqliteConnection ? "strftime('%Y-%m-%d %H:%M:%f','now')" : "SYSUTCDATETIME()";

    internal IReadOnlyList<PreparationAttempt> Read(string scope, string? eventId, string phase)
    {
        using var command = db.CreateCommand();
        var limit = db is SqliteConnection ? "LIMIT 50" : "";
        var top = db is SqliteConnection ? "" : "TOP (50)";
        command.CommandText = $"""
            SELECT {top} AttemptId, TriggerKind, StartedUtc, FinishedUtc, Outcome, ExitCode,
                ROW_NUMBER() OVER (ORDER BY AttemptSequence), RetryActor, AuditEventId
            FROM {table}
            WHERE ScopeKey = @scope AND EventKey = @event AND Phase = @phase
            ORDER BY AttemptSequence DESC {limit}
            """;
        Bind(command, "@scope", scope);
        Bind(command, "@event", eventId ?? "");
        Bind(command, "@phase", phase);
        using var reader = command.ExecuteReader();
        var result = new List<PreparationAttempt>();
        DateTimeOffset Utc(int column) => new(reader.GetDateTime(column), TimeSpan.Zero);
        while (reader.Read())
            result.Add(new(Guid.ParseExact(reader.GetString(0), "N"), reader.GetInt64(6),
                Enum.Parse<PreparationTrigger>(reader.GetString(1)), Utc(2), reader.IsDBNull(3) ? null : Utc(3),
                reader.IsDBNull(4) ? PreparationOutcome.Unconfirmed : Enum.Parse<PreparationOutcome>(reader.GetString(4)),
                reader.IsDBNull(5) ? null : reader.GetInt32(5))
            {
                RetryAudit = reader.IsDBNull(7) || reader.IsDBNull(8) ? null :
                    new(reader.GetString(7), Guid.ParseExact(reader.GetString(8), "N"))
            });
        return result;
    }

    internal void Run(string scope, string? eventId, string phase, PreparationTrigger trigger,
        Func<Guid, ScriptResult> execute, Action<DbTransaction>? complete = null, PreparationRetryAudit? audit = null)
    {
        var id = Guid.NewGuid();
        using (var start = Command(id, $"""
            INSERT INTO {table}(AttemptId, ScopeKey, EventKey, Phase, TriggerKind, StartedUtc, RetryActor, AuditEventId)
            VALUES (@attempt, @scope, @event, @phase, @trigger, {now}, @actor, @audit)
            """))
        {
            Bind(start, "@scope", scope);
            Bind(start, "@event", eventId ?? "");
            Bind(start, "@phase", phase);
            Bind(start, "@trigger", trigger.ToString());
            Bind(start, "@actor", (object?)audit?.Actor ?? DBNull.Value);
            Bind(start, "@audit", (object?)audit?.AuditEventId.ToString("N") ?? DBNull.Value);
            start.ExecuteNonQuery();
        }

        // A crash leaves the committed start unconfirmed. Never infer success from a lost session.
        var result = execute(id);
        using var transaction = db.BeginTransaction();
        using var finish = Command(id, $"""
            UPDATE {table} SET FinishedUtc = {now}, Outcome = @outcome, ExitCode = @exit
            WHERE AttemptId = @attempt AND FinishedUtc IS NULL
            """);
        finish.Transaction = transaction;
        Bind(finish, "@outcome", result.Outcome.ToString());
        Bind(finish, "@exit", (object?)result.ExitCode ?? DBNull.Value);
        if (finish.ExecuteNonQuery() != 1) throw new InvalidOperationException("Preparation attempt unavailable.");
        if (result.Outcome == PreparationOutcome.Succeeded) complete?.Invoke(transaction);
        transaction.Commit();

        if (result.Outcome == PreparationOutcome.TimedOut)
            throw new TimeoutException($"Storage {phase} preparation timed out.");
        if (result.Outcome != PreparationOutcome.Succeeded)
            throw new InvalidOperationException($"Storage {phase} preparation failed.");
    }

    private DbCommand Command(Guid id, string sql)
    {
        var command = db.CreateCommand();
        if (resource is not null)
        {
            Bind(command, "@resource", resource);
            sql = """
                IF ISNULL(APPLOCK_MODE('public', @resource, 'Session'), 'NoLock') <> 'Exclusive'
                    THROW 51000, 'Missing lifecycle lock.', 1;
                """ + Environment.NewLine + sql;
        }
        command.CommandText = sql;
        Bind(command, "@attempt", id.ToString("N"));
        return command;
    }

    private static void Bind(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
