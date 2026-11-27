using System.Globalization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChronoRule.Core.Persistence;

public sealed class VariableRepository : IVariableRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public VariableRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<List<AutomationVariable>> GetAllAsync(CancellationToken ct = default)
    {
        var list = new List<AutomationVariable>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT CompositeKey, Scope, RuleId, KeyName, DataType, Value, DayKey, UpdatedUtc
            FROM AutomationVariables
            ORDER BY Scope ASC, KeyName ASC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(MapVariable(reader));
        }

        return list;
    }

    public async Task<AutomationVariable?> GetByCompositeKeyAsync(string compositeKey, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT CompositeKey, Scope, RuleId, KeyName, DataType, Value, DayKey, UpdatedUtc
            FROM AutomationVariables
            WHERE CompositeKey = $key;
            """;
        cmd.Parameters.AddWithValue("$key", compositeKey);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        return await reader.ReadAsync(ct).ConfigureAwait(false) ? MapVariable(reader) : null;
    }

    public async Task UpsertAsync(AutomationVariable variable, CancellationToken ct = default)
    {
        variable.Id = AutomationVariable.BuildCompositeId(variable.Scope, variable.RuleId, variable.Key);
        variable.UpdatedUtc = DateTime.UtcNow;

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO AutomationVariables
                (CompositeKey, Scope, RuleId, KeyName, DataType, Value, DayKey, UpdatedUtc)
            VALUES
                ($compKey, $scope, $ruleId, $keyName, $dataType, $value, $dayKey, $updated)
            ON CONFLICT(CompositeKey) DO UPDATE SET
                DataType = excluded.DataType,
                Value = excluded.Value,
                DayKey = excluded.DayKey,
                UpdatedUtc = excluded.UpdatedUtc;
            """;
        cmd.Parameters.AddWithValue("$compKey", variable.Id);
        cmd.Parameters.AddWithValue("$scope", (int)variable.Scope);
        cmd.Parameters.AddWithValue("$ruleId", variable.RuleId.HasValue ? variable.RuleId.Value.ToString() : DBNull.Value);
        cmd.Parameters.AddWithValue("$keyName", variable.Key.Trim());
        cmd.Parameters.AddWithValue("$dataType", (int)variable.DataType);
        cmd.Parameters.AddWithValue("$value", variable.Value ?? string.Empty);
        cmd.Parameters.AddWithValue("$dayKey", string.IsNullOrEmpty(variable.DayKey) ? DBNull.Value : variable.DayKey);
        cmd.Parameters.AddWithValue("$updated", variable.UpdatedUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string compositeKey, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM AutomationVariables WHERE CompositeKey = $key;";
        cmd.Parameters.AddWithValue("$key", compositeKey);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteByRuleAsync(Guid ruleId, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM AutomationVariables WHERE RuleId = $ruleId;";
        cmd.Parameters.AddWithValue("$ruleId", ruleId.ToString());
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<int> ResetDailyVariablesAsync(string newDayKey, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE AutomationVariables
            SET Value = CASE DataType
                    WHEN 1 THEN '0'
                    WHEN 2 THEN 'false'
                    ELSE ''
                END,
                DayKey = $dayKey,
                UpdatedUtc = $updated
            WHERE Scope = $dailyScope;
            """;
        cmd.Parameters.AddWithValue("$dayKey", newDayKey);
        cmd.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$dailyScope", (int)VariableScope.Daily);
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static AutomationVariable MapVariable(SqliteDataReader reader)
    {
        return new AutomationVariable
        {
            Id = reader.GetString(0),
            Scope = (VariableScope)reader.GetInt32(1),
            RuleId = reader.IsDBNull(2) ? null : Guid.Parse(reader.GetString(2)),
            Key = reader.GetString(3),
            DataType = (VariableDataType)reader.GetInt32(4),
            Value = reader.GetString(5),
            DayKey = reader.IsDBNull(6) ? string.Empty : reader.GetString(6),
            UpdatedUtc = DateTime.Parse(reader.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)
        };
    }
}
