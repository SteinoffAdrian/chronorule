using System.Globalization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChronoRule.Core.Persistence;

public sealed class ExecutionLogRepository : IExecutionLogRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ExecutionLogRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task InsertAsync(RuleExecutionLog log, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO RuleExecutionLogs
                (RuleId, RuleName, TriggerSource, ExecutedAtUtc, ActionPerformed, ResultMessage, Status, ErrorMessage, DurationMs,
                 ContextProcessName, ContextWindowTitle, ContextTabId,
                 ExecutionTraceJson, ConditionTraceJson, HasUndoableActions)
            VALUES
                ($ruleId, $ruleName, $triggerSource, $executedAt, $action, $result, $status, $error, $duration,
                 $ctxProc, $ctxTitle, $ctxTabId,
                 $execTrace, $condTrace, $hasUndo);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$ruleId", log.RuleId.ToString());
        cmd.Parameters.AddWithValue("$ruleName", log.RuleName);
        cmd.Parameters.AddWithValue("$triggerSource", log.TriggerSource);
        cmd.Parameters.AddWithValue("$executedAt", log.ExecutedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$action", log.ActionPerformed);
        cmd.Parameters.AddWithValue("$result", log.ResultMessage);
        cmd.Parameters.AddWithValue("$status", (int)log.Status);
        cmd.Parameters.AddWithValue("$error", (object?)log.ErrorMessage ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$duration", log.DurationMs);
        cmd.Parameters.AddWithValue("$ctxProc", (object?)log.ContextProcessName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ctxTitle", (object?)log.ContextWindowTitle ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ctxTabId", (object?)log.ContextTabId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$execTrace", (object?)log.ExecutionTraceJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$condTrace", (object?)log.ConditionTraceJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$hasUndo", log.HasUndoableActions ? 1 : 0);

        log.Id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
    }

    public async Task<List<RuleExecutionLog>> QueryAsync(
        Guid? ruleId = null,
        ExecutionStatus? status = null,
        int limit = 500,
        CancellationToken ct = default)
    {
        var list = new List<RuleExecutionLog>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, RuleId, RuleName, TriggerSource, ExecutedAtUtc, ActionPerformed, ResultMessage, Status, ErrorMessage, DurationMs,
                   ContextProcessName, ContextWindowTitle, ContextTabId,
                   ExecutionTraceJson, ConditionTraceJson, HasUndoableActions
            FROM RuleExecutionLogs
            WHERE ($ruleId IS NULL OR RuleId = $ruleId)
              AND ($status IS NULL OR Status = $status)
            ORDER BY ExecutedAtUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$ruleId", ruleId.HasValue ? ruleId.Value.ToString() : DBNull.Value);
        cmd.Parameters.AddWithValue("$status", status.HasValue ? (int)status.Value : DBNull.Value);
        cmd.Parameters.AddWithValue("$limit", limit);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new RuleExecutionLog
            {
                Id = reader.GetInt64(0),
                RuleId = Guid.Parse(reader.GetString(1)),
                RuleName = reader.GetString(2),
                TriggerSource = reader.GetString(3),
                ExecutedAtUtc = DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal),
                ActionPerformed = reader.GetString(5),
                ResultMessage = reader.GetString(6),
                Status = (ExecutionStatus)reader.GetInt32(7),
                ErrorMessage = reader.IsDBNull(8) ? null : reader.GetString(8),
                DurationMs = reader.GetInt64(9),
                ContextProcessName = reader.IsDBNull(10) ? null : reader.GetString(10),
                ContextWindowTitle = reader.IsDBNull(11) ? null : reader.GetString(11),
                ContextTabId = reader.IsDBNull(12) ? null : reader.GetString(12),
                ExecutionTraceJson = reader.FieldCount > 13 && !reader.IsDBNull(13) ? reader.GetString(13) : null,
                ConditionTraceJson = reader.FieldCount > 14 && !reader.IsDBNull(14) ? reader.GetString(14) : null,
                HasUndoableActions = reader.FieldCount > 15 && !reader.IsDBNull(15) && reader.GetInt32(15) == 1
            });
        }

        return list;
    }

    public async Task DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM RuleExecutionLogs WHERE ExecutedAtUtc < $cutoff;";
        cmd.Parameters.AddWithValue("$cutoff", cutoffUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task ClearAllAsync(CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM RuleExecutionLogs;";
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
