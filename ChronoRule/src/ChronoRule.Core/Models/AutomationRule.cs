namespace ChronoRule.Core.Models;

public sealed class AutomationRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
    public int CooldownSeconds { get; set; } = 30;
    public bool StopOnActionError { get; set; } = true;
    public ConditionMatchMode ConditionMatchMode { get; set; } = ConditionMatchMode.All;

    // v4 Part 2: Priority, branching flow, finally block & policy overrides
    public int Priority { get; set; } = 50;
    public bool IgnoreQuietHours { get; set; }
    public bool BypassGlobalRateLimit { get; set; }

    public TriggerConfig Trigger { get; set; } = new();
    public List<ConditionConfig> Conditions { get; set; } = new();
    public List<ActionConfig> Actions { get; set; } = new();
    public List<FlowStep> FlowSteps { get; set; } = new();
    public List<ActionConfig> FinallyActions { get; set; } = new();

    public DateTime? LastExecutedUtc { get; set; }
    public DateTime? NextScheduledExecutionUtc { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public AutomationRule Clone()
    {
        return new AutomationRule
        {
            Id = Id,
            Name = Name,
            Description = Description,
            IsEnabled = IsEnabled,
            CooldownSeconds = CooldownSeconds,
            StopOnActionError = StopOnActionError,
            ConditionMatchMode = ConditionMatchMode,
            Priority = Priority,
            IgnoreQuietHours = IgnoreQuietHours,
            BypassGlobalRateLimit = BypassGlobalRateLimit,
            Trigger = Trigger.Clone(),
            Conditions = Conditions.Select(c => c.Clone()).ToList(),
            Actions = Actions.OrderBy(a => a.Order).Select(a => a.Clone()).ToList(),
            FlowSteps = FlowSteps.Select(s => s.Clone()).ToList(),
            FinallyActions = FinallyActions.OrderBy(a => a.Order).Select(a => a.Clone()).ToList(),
            LastExecutedUtc = LastExecutedUtc,
            NextScheduledExecutionUtc = NextScheduledExecutionUtc,
            CreatedUtc = CreatedUtc,
            UpdatedUtc = UpdatedUtc
        };
    }
}
