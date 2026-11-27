using System.Globalization;
using System.Text.Json;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChronoRule.Core.Persistence;

public sealed class RuleRepository : IRuleRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public RuleRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<List<AutomationRule>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<AutomationRule>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Description, IsEnabled, CooldownSeconds, StopOnActionError,
                   TriggerJson, ConditionsJson, ActionsJson,
                   LastExecutedUtc, NextScheduledExecutionUtc, CreatedUtc, UpdatedUtc, ConditionMatchMode,
                   Priority, IgnoreQuietHours, BypassGlobalRateLimit, FlowStepsJson, FinallyActionsJson
            FROM AutomationRules
            ORDER BY Priority DESC, Name ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(MapRule(reader));
        }
        return list;
    }

    public async Task<AutomationRule?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, Name, Description, IsEnabled, CooldownSeconds, StopOnActionError,
                   TriggerJson, ConditionsJson, ActionsJson,
                   LastExecutedUtc, NextScheduledExecutionUtc, CreatedUtc, UpdatedUtc, ConditionMatchMode,
                   Priority, IgnoreQuietHours, BypassGlobalRateLimit, FlowStepsJson, FinallyActionsJson
            FROM AutomationRules
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapRule(reader) : null;
    }

    public async Task SaveAsync(AutomationRule rule, CancellationToken ct = default)
    {
        rule.UpdatedUtc = DateTime.UtcNow;
        if (rule.CreatedUtc == default)
        {
            rule.CreatedUtc = rule.UpdatedUtc;
        }

        for (int i = 0; i < rule.Actions.Count; i++)
        {
            rule.Actions[i].Order = i;
        }
        for (int i = 0; i < rule.FinallyActions.Count; i++)
        {
            rule.FinallyActions[i].Order = i;
        }
        NormalizeFlowOrders(rule.FlowSteps);

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AutomationRules
                (Id, Name, Description, IsEnabled, CooldownSeconds, StopOnActionError, ConditionMatchMode,
                 TriggerJson, ConditionsJson, ActionsJson,
                 LastExecutedUtc, NextScheduledExecutionUtc, CreatedUtc, UpdatedUtc,
                 Priority, IgnoreQuietHours, BypassGlobalRateLimit, FlowStepsJson, FinallyActionsJson)
            VALUES
                ($id, $name, $desc, $enabled, $cooldown, $stopOnError, $matchMode,
                 $trigger, $conditions, $actions,
                 $lastExec, $nextExec, $created, $updated,
                 $priority, $ignoreQuiet, $bypassRate, $flowSteps, $finallyActions)
            ON CONFLICT(Id) DO UPDATE SET
                Name = excluded.Name,
                Description = excluded.Description,
                IsEnabled = excluded.IsEnabled,
                CooldownSeconds = excluded.CooldownSeconds,
                StopOnActionError = excluded.StopOnActionError,
                ConditionMatchMode = excluded.ConditionMatchMode,
                TriggerJson = excluded.TriggerJson,
                ConditionsJson = excluded.ConditionsJson,
                ActionsJson = excluded.ActionsJson,
                NextScheduledExecutionUtc = excluded.NextScheduledExecutionUtc,
                UpdatedUtc = excluded.UpdatedUtc,
                Priority = excluded.Priority,
                IgnoreQuietHours = excluded.IgnoreQuietHours,
                BypassGlobalRateLimit = excluded.BypassGlobalRateLimit,
                FlowStepsJson = excluded.FlowStepsJson,
                FinallyActionsJson = excluded.FinallyActionsJson;
            """;
        cmd.Parameters.AddWithValue("$id", rule.Id.ToString());
        cmd.Parameters.AddWithValue("$name", rule.Name.Trim());
        cmd.Parameters.AddWithValue("$desc", rule.Description ?? string.Empty);
        cmd.Parameters.AddWithValue("$enabled", rule.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$cooldown", Math.Max(0, rule.CooldownSeconds));
        cmd.Parameters.AddWithValue("$stopOnError", rule.StopOnActionError ? 1 : 0);
        cmd.Parameters.AddWithValue("$matchMode", (int)rule.ConditionMatchMode);
        cmd.Parameters.AddWithValue("$trigger", JsonSerializer.Serialize(rule.Trigger, JsonOptions));
        cmd.Parameters.AddWithValue("$conditions", JsonSerializer.Serialize(rule.Conditions, JsonOptions));
        cmd.Parameters.AddWithValue("$actions", JsonSerializer.Serialize(rule.Actions, JsonOptions));
        cmd.Parameters.AddWithValue("$lastExec", rule.LastExecutedUtc.HasValue ? rule.LastExecutedUtc.Value.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$nextExec", rule.NextScheduledExecutionUtc.HasValue ? rule.NextScheduledExecutionUtc.Value.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$created", rule.CreatedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$updated", rule.UpdatedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$priority", Math.Clamp(rule.Priority, 0, 100));
        cmd.Parameters.AddWithValue("$ignoreQuiet", rule.IgnoreQuietHours ? 1 : 0);
        cmd.Parameters.AddWithValue("$bypassRate", rule.BypassGlobalRateLimit ? 1 : 0);
        cmd.Parameters.AddWithValue("$flowSteps", rule.FlowSteps.Count > 0 ? JsonSerializer.Serialize(rule.FlowSteps, JsonOptions) : DBNull.Value);
        cmd.Parameters.AddWithValue("$finallyActions", rule.FinallyActions.Count > 0 ? JsonSerializer.Serialize(rule.FinallyActions, JsonOptions) : DBNull.Value);

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static void NormalizeFlowOrders(List<FlowStep> steps)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(steps[i].Id))
            {
                steps[i].Id = $"step_{i + 1}";
            }
            NormalizeFlowOrders(steps[i].ThenSteps);
            NormalizeFlowOrders(steps[i].ElseSteps);
            foreach (var branch in steps[i].ParallelBranches)
            {
                NormalizeFlowOrders(branch);
            }
        }
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM AutomationRules WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task UpdateLastExecutedAsync(Guid id, DateTime executedUtc, DateTime? nextScheduledUtc, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE AutomationRules
            SET LastExecutedUtc = $lastExec,
                NextScheduledExecutionUtc = $nextExec
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id.ToString());
        cmd.Parameters.AddWithValue("$lastExec", executedUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$nextExec", nextScheduledUtc.HasValue ? nextScheduledUtc.Value.ToString("O") : DBNull.Value);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static AutomationRule MapRule(SqliteDataReader reader)
    {
        var triggerJson = reader.GetString(6);
        var conditionsJson = reader.GetString(7);
        var actionsJson = reader.GetString(8);

        var flowStepsJson = reader.FieldCount > 17 && !reader.IsDBNull(17) ? reader.GetString(17) : null;
        var finallyActionsJson = reader.FieldCount > 18 && !reader.IsDBNull(18) ? reader.GetString(18) : null;

        return new AutomationRule
        {
            Id = Guid.Parse(reader.GetString(0)),
            Name = reader.GetString(1),
            Description = reader.GetString(2),
            IsEnabled = reader.GetInt32(3) == 1,
            CooldownSeconds = reader.GetInt32(4),
            StopOnActionError = reader.GetInt32(5) == 1,
            Trigger = JsonSerializer.Deserialize<TriggerConfig>(triggerJson, JsonOptions) ?? new TriggerConfig(),
            Conditions = JsonSerializer.Deserialize<List<ConditionConfig>>(conditionsJson, JsonOptions) ?? new(),
            Actions = JsonSerializer.Deserialize<List<ActionConfig>>(actionsJson, JsonOptions) ?? new(),
            LastExecutedUtc = reader.IsDBNull(9) ? null : ParseUtc(reader.GetString(9)),
            NextScheduledExecutionUtc = reader.IsDBNull(10) ? null : ParseUtc(reader.GetString(10)),
            CreatedUtc = ParseUtc(reader.GetString(11)),
            UpdatedUtc = ParseUtc(reader.GetString(12)),
            ConditionMatchMode = reader.FieldCount > 13 && !reader.IsDBNull(13) ? (ConditionMatchMode)reader.GetInt32(13) : ConditionMatchMode.All,
            Priority = reader.FieldCount > 14 && !reader.IsDBNull(14) ? reader.GetInt32(14) : 50,
            IgnoreQuietHours = reader.FieldCount > 15 && !reader.IsDBNull(15) && reader.GetInt32(15) == 1,
            BypassGlobalRateLimit = reader.FieldCount > 16 && !reader.IsDBNull(16) && reader.GetInt32(16) == 1,
            FlowSteps = string.IsNullOrWhiteSpace(flowStepsJson)
                ? new()
                : JsonSerializer.Deserialize<List<FlowStep>>(flowStepsJson, JsonOptions) ?? new(),
            FinallyActions = string.IsNullOrWhiteSpace(finallyActionsJson)
                ? new()
                : JsonSerializer.Deserialize<List<ActionConfig>>(finallyActionsJson, JsonOptions) ?? new()
        };
    }

    private static DateTime ParseUtc(string iso)
    {
        return DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
    }
}
