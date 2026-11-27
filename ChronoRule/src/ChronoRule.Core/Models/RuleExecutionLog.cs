using System.Text.Json;
using System.Text.Json.Serialization;
using ChronoRule.Core.Services;

namespace ChronoRule.Core.Models;

public sealed class RuleExecutionLog
{
    private static readonly JsonSerializerOptions TraceJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public long Id { get; set; }
    public Guid RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    public string TriggerSource { get; set; } = string.Empty;
    public DateTime ExecutedAtUtc { get; set; } = DateTime.UtcNow;
    public string ActionPerformed { get; set; } = string.Empty;
    public string ResultMessage { get; set; } = string.Empty;
    public ExecutionStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
    public long DurationMs { get; set; }

    public string? ContextProcessName { get; set; }
    public string? ContextWindowTitle { get; set; }
    public string? ContextTabId { get; set; }

    // v4 Part 2: Execution route, condition reasons & undo flag
    public string? ExecutionTraceJson { get; set; }
    public string? ConditionTraceJson { get; set; }
    public bool HasUndoableActions { get; set; }

    public DateTime ExecutedAtLocal => ExecutedAtUtc.ToLocalTime();

    public string ResolvedContextTabId => !string.IsNullOrWhiteSpace(ContextTabId)
        ? ContextTabId
        : TabIdentityService.ComputeTabUniqueId(ContextProcessName, ContextWindowTitle);

    [JsonIgnore]
    public List<ExecutionTraceStep> ExecutionTrace => DeserializeList<ExecutionTraceStep>(ExecutionTraceJson);

    [JsonIgnore]
    public List<ConditionTraceEntry> ConditionTrace => DeserializeList<ConditionTraceEntry>(ConditionTraceJson);

    private static List<T> DeserializeList<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<T>();
        try
        {
            return JsonSerializer.Deserialize<List<T>>(json, TraceJsonOptions) ?? new List<T>();
        }
        catch
        {
            return new List<T>();
        }
    }
}
