namespace ChronoRule.Core.Models;

public sealed class AutomationVariable
{
    public string Id { get; set; } = string.Empty;
    public VariableScope Scope { get; set; } = VariableScope.Global;
    public Guid? RuleId { get; set; }
    public string Key { get; set; } = string.Empty;
    public VariableDataType DataType { get; set; } = VariableDataType.Text;
    public string Value { get; set; } = string.Empty;
    public string DayKey { get; set; } = string.Empty;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public static string BuildCompositeId(VariableScope scope, Guid? ruleId, string key)
    {
        var rulePart = scope == VariableScope.Rule && ruleId.HasValue
            ? ruleId.Value.ToString("N")
            : "_";
        return $"{(int)scope}:{rulePart}:{key.Trim().ToLowerInvariant()}";
    }

    public static string GetDefaultValueForType(VariableDataType type)
    {
        return type switch
        {
            VariableDataType.Number => "0",
            VariableDataType.Boolean => "false",
            VariableDataType.DateTime => string.Empty,
            _ => string.Empty
        };
    }

    public AutomationVariable Clone() => new()
    {
        Id = Id,
        Scope = Scope,
        RuleId = RuleId,
        Key = Key,
        DataType = DataType,
        Value = Value,
        DayKey = DayKey,
        UpdatedUtc = UpdatedUtc
    };
}
