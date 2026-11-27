using System.Text.Json.Serialization;
using ChronoRule.Core.Localization;

namespace ChronoRule.Core.Models;

public sealed class FlowStep
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public FlowStepType StepType { get; set; } = FlowStepType.Action;
    public string Label { get; set; } = string.Empty;

    // Action step + optional error handling (retries, exponential backoff, fallback route)
    public ActionConfig Action { get; set; } = new();
    public int RetryCount { get; set; } = 0;
    public int RetryDelaySeconds { get; set; } = 2;
    public bool UseExponentialBackoff { get; set; } = true;
    public ActionConfig? FallbackAction { get; set; }

    // Branching / LoopUntil / WaitForCondition conditions
    public ConditionMatchMode ConditionMatchMode { get; set; } = ConditionMatchMode.All;
    public List<ConditionConfig> Conditions { get; set; } = new();
    public List<FlowStep> ThenSteps { get; set; } = new();
    public List<FlowStep> ElseSteps { get; set; } = new();

    // Parallel branches (implicit Join point awaits all branches)
    public List<List<FlowStep>> ParallelBranches { get; set; } = new();

    // Bounds for LoopUntil and WaitForCondition
    public int MaxIterations { get; set; } = 5;
    public int LoopIntervalSeconds { get; set; } = 5;
    public int WaitTimeoutSeconds { get; set; } = 30;

    [JsonIgnore]
    public string Summary
    {
        get
        {
            var retryTag = RetryCount > 0 ? $" [x{RetryCount}]" : string.Empty;
            var fallbackTag = FallbackAction is not null ? $" ↳ {FallbackAction.Summary}" : string.Empty;
            return StepType switch
            {
                FlowStepType.Action => $"{Action.Summary}{retryTag}{fallbackTag}",
                FlowStepType.IfElse => LocalizationManager.Format(
                    "FlowSum_IfElse",
                    Conditions.Count,
                    ThenSteps.Count,
                    ElseSteps.Count),
                FlowStepType.LoopUntil => LocalizationManager.Format(
                    "FlowSum_LoopUntil",
                    MaxIterations,
                    LoopIntervalSeconds,
                    ThenSteps.Count),
                FlowStepType.WaitForCondition => LocalizationManager.Format(
                    "FlowSum_WaitCond",
                    WaitTimeoutSeconds,
                    Conditions.Count),
                FlowStepType.Parallel => LocalizationManager.Format(
                    "FlowSum_Parallel",
                    ParallelBranches.Count),
                _ => StepType.ToString()
            };
        }
    }

    public FlowStep Clone()
    {
        return new FlowStep
        {
            Id = Id,
            StepType = StepType,
            Label = Label,
            Action = Action.Clone(),
            RetryCount = RetryCount,
            RetryDelaySeconds = RetryDelaySeconds,
            UseExponentialBackoff = UseExponentialBackoff,
            FallbackAction = FallbackAction?.Clone(),
            ConditionMatchMode = ConditionMatchMode,
            Conditions = Conditions.Select(c => c.Clone()).ToList(),
            ThenSteps = ThenSteps.Select(s => s.Clone()).ToList(),
            ElseSteps = ElseSteps.Select(s => s.Clone()).ToList(),
            ParallelBranches = ParallelBranches.Select(b => b.Select(s => s.Clone()).ToList()).ToList(),
            MaxIterations = MaxIterations,
            LoopIntervalSeconds = LoopIntervalSeconds,
            WaitTimeoutSeconds = WaitTimeoutSeconds
        };
    }
}

public sealed class ConditionTraceEntry
{
    public string Summary { get; set; } = string.Empty;
    public bool Passed { get; set; }
    public bool Negated { get; set; }
    public string Detail { get; set; } = string.Empty;

    [JsonIgnore]
    public string StatusSymbol => Passed ? "✓" : "✕";
}

public sealed class ExecutionTraceStep
{
    public string StepId { get; set; } = string.Empty;
    public string BranchPath { get; set; } = "Main";
    public string Label { get; set; } = string.Empty;
    public ExecutionStatus Status { get; set; }
    public int Attempts { get; set; } = 1;
    public long DurationMs { get; set; }
    public string Message { get; set; } = string.Empty;
    public Dictionary<string, string> OutputData { get; set; } = new();

    [JsonIgnore]
    public string OutputsPreview => OutputData.Count == 0
        ? string.Empty
        : string.Join(", ", OutputData.Select(kv => $"{kv.Key}={kv.Value}"));
}

public sealed class UndoableActionRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RuleId { get; set; }
    public long ExecutionLogId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    public ActionType ActionType { get; set; }
    public UndoCommandType CommandType { get; set; }
    public string Description { get; set; } = string.Empty;
    public Dictionary<string, string> Payload { get; set; } = new();
    public DateTime ExecutedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresAtUtc { get; set; } = DateTime.UtcNow.AddMinutes(15);
    public bool IsUndone { get; set; }

    [JsonIgnore]
    public string DisplayTime => ExecutedAtUtc.ToLocalTime().ToString("HH:mm:ss");
}
