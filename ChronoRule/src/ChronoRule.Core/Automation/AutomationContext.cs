using System.Collections.Concurrent;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Automation;

public sealed class AutomationContext
{
    public DateTime NowLocal { get; init; } = DateTime.Now;
    public DateTime NowUtc { get; init; } = DateTime.UtcNow;
    public string TriggerSource { get; init; } = string.Empty;
    public string? TriggerProcessName { get; init; }
    public ForegroundWindowInfo? ForegroundWindow { get; init; }
    public ForegroundWindowInfo? TriggerWindow { get; init; }
    public IReadOnlyCollection<string> RunningProcesses { get; init; } = Array.Empty<string>();
    public IReadOnlyList<OpenWindowInfo> OpenWindows { get; init; } = Array.Empty<OpenWindowInfo>();
    public bool IsUserIdle { get; init; }
    public TimeSpan IdleDuration { get; init; }
    public TimeSpan ContinuousActivity { get; init; }
    public TimeSpan DailyActiveDuration { get; init; }
    public bool IsManualTest { get; init; }

    public int RecursionDepth { get; init; }
    public HashSet<Guid> VisitedRuleIds { get; init; } = new();
    public Func<Guid, AutomationContext, CancellationToken, Task<RuleExecutionLog>>? TriggerRuleCallback { get; init; }

    // v4 Part 2: Variables & Action Outputs
    public Guid CurrentRuleId { get; set; }
    public IVariableService? VariableService { get; init; }
    public ConcurrentDictionary<string, string> LastOutputs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentDictionary<string, Dictionary<string, string>> StepOutputs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ExecutionStatus LastStepStatus { get; set; } = ExecutionStatus.Success;
    public string LastStepError { get; set; } = string.Empty;
    public bool LastStepSucceeded => LastStepStatus is ExecutionStatus.Success or ExecutionStatus.Warning;

    // v4 Part 3: Context profile & environment signals
    public Guid? ActiveContextProfileId { get; init; }
    public string ActiveContextProfileName { get; init; } = string.Empty;
    public string? CurrentWifiSsid { get; init; }
    public bool IsWifiConnected { get; init; }
    public bool IsOnBattery { get; init; }
    public int BatteryPercent { get; init; } = -1;
    public int ExternalMonitorCount { get; init; } = 1;
    public bool IsCameraActive { get; init; }
    public bool IsMicrophoneActive { get; init; }
    public string? TriggerFilePath { get; init; }
    public string? TriggerDriveLetter { get; init; }
    public string? ClipboardPreview { get; init; }

    public void RecordStepOutcome(string? stepId, ActionExecutionOutcome outcome)
    {
        LastStepStatus = outcome.Status;
        LastStepError = outcome.ErrorMessage ?? string.Empty;

        var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["status"] = outcome.Status.ToString(),
            ["message"] = outcome.Message,
            ["succeeded"] = (outcome.Status is ExecutionStatus.Success or ExecutionStatus.Warning) ? "true" : "false"
        };

        if (!string.IsNullOrWhiteSpace(outcome.ErrorMessage))
        {
            data["error"] = outcome.ErrorMessage;
        }

        if (outcome.OutputData is not null)
        {
            foreach (var kv in outcome.OutputData)
            {
                data[kv.Key] = kv.Value;
            }
        }

        LastOutputs.Clear();
        foreach (var kv in data)
        {
            LastOutputs[kv.Key] = kv.Value;
        }

        if (!string.IsNullOrWhiteSpace(stepId))
        {
            StepOutputs[stepId] = data;
        }
    }
}
