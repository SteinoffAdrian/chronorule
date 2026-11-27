using System.Text.Json.Serialization;
using ChronoRule.Core.Localization;

namespace ChronoRule.Core.Models;

public sealed class ConditionConfig
{
    public ConditionType Type { get; set; }
    public bool Negate { get; set; }

    public TimeSpan StartTime { get; set; } = new(8, 0, 0);
    public TimeSpan EndTime { get; set; } = new(18, 0, 0);
    public List<DayOfWeek> DaysOfWeek { get; set; } = new();
    public string TargetProcessName { get; set; } = string.Empty;
    public string TargetWindowTitle { get; set; } = string.Empty;
    public string TargetTabId { get; set; } = string.Empty;
    public TitleMatchMode TitleMatchMode { get; set; } = TitleMatchMode.Contains;
    public bool ExpectedIsIdle { get; set; }
    public int MinimumMinutes { get; set; } = 30;
    public bool ExpectedMatchAtLeast { get; set; } = true;

    // v4 Part 2: Variable & Step Result conditions
    public string VariableKey { get; set; } = string.Empty;
    public VariableScope VariableScope { get; set; } = VariableScope.Global;
    public VariableCompareOperator VariableOperator { get; set; } = VariableCompareOperator.Equals;
    public string VariableExpectedValue { get; set; } = string.Empty;
    public string StepIdFilter { get; set; } = string.Empty;

    // v4 Part 3: Context & Environment conditions
    public Guid? TargetContextProfileId { get; set; }
    public string TargetContextProfileName { get; set; } = string.Empty;
    public string TargetWifiSsid { get; set; } = string.Empty;
    public int BatteryPercentThreshold { get; set; } = 25;
    public bool ExpectPluggedIn { get; set; }
    public MediaDeviceKind MediaKind { get; set; } = MediaDeviceKind.Any;

    // v4 Part 4: Plugin Condition extension fields
    public string PluginId { get; set; } = string.Empty;
    public string PluginComponentId { get; set; } = string.Empty;
    public Dictionary<string, string> PluginParameters { get; set; } = new();

    [JsonIgnore]
    public string Summary
    {
        get
        {
            var tabTarget = !string.IsNullOrWhiteSpace(TargetTabId)
                ? $"[{TargetTabId}]"
                : TargetWindowTitle;

            var core = Type switch
            {
                ConditionType.TimeRange => LocalizationManager.Format("Sum_Cond_TimeRange", $"{StartTime:hh\\:mm}", $"{EndTime:hh\\:mm}"),
                ConditionType.DaysOfWeek => LocalizationManager.Format(
                    "Sum_Cond_DaysOfWeek",
                    DaysOfWeek.Count > 0
                        ? string.Join(", ", DaysOfWeek.Select(LocalizationManager.GetShortDay))
                        : LocalizationManager.Get("Day_None")),
                ConditionType.ApplicationRunning => LocalizationManager.Format("Sum_Cond_AppRunning", TargetProcessName),
                ConditionType.ApplicationFocused => LocalizationManager.Format("Sum_Cond_AppFocused", string.IsNullOrWhiteSpace(TargetProcessName) ? tabTarget : TargetProcessName),
                ConditionType.IdleState => ExpectedIsIdle ? LocalizationManager.Get("Sum_Cond_Idle") : LocalizationManager.Get("Sum_Cond_Active"),
                ConditionType.RuleEnabled => LocalizationManager.Get("Sum_Cond_RuleEnabled"),
                ConditionType.ContinuousActivityMinutes => LocalizationManager.Format("Sum_Cond_Continuous", MinimumMinutes),
                ConditionType.WindowTitleMatches => LocalizationManager.Format("Cond_WindowTitleFormat", tabTarget),
                ConditionType.TabUniqueIdActive => LocalizationManager.Format("Cond_TabIdFormat", TargetTabId),
                ConditionType.AnyProcessRunning => LocalizationManager.Format("Cond_AnyProcFormat", TargetProcessName),
                ConditionType.DailyActiveMinutes => ExpectedMatchAtLeast
                    ? LocalizationManager.Format("Cond_DailyMinAtLeastFormat", MinimumMinutes)
                    : LocalizationManager.Format("Cond_DailyMinAtMostFormat", MinimumMinutes),
                ConditionType.TabOpenAnywhere => LocalizationManager.Format("Cond_TabOpenFormat", string.IsNullOrWhiteSpace(tabTarget) ? TargetProcessName : tabTarget),
                ConditionType.VariableMatches => LocalizationManager.Format(
                    "CondSum_VarMatches",
                    LocalizationManager.GetEnumLabel(VariableScope),
                    VariableKey,
                    LocalizationManager.GetEnumLabel(VariableOperator),
                    VariableExpectedValue),
                ConditionType.LastStepSucceeded => LocalizationManager.Format(
                    "CondSum_LastStepOk",
                    string.IsNullOrWhiteSpace(StepIdFilter) ? "last" : StepIdFilter),
                ConditionType.ContextProfileActive => LocalizationManager.Format(
                    "CondSum_ProfileActive",
                    string.IsNullOrWhiteSpace(TargetContextProfileName) ? TargetContextProfileId?.ToString() ?? "?" : TargetContextProfileName),
                ConditionType.WifiSsidMatches => LocalizationManager.Format("CondSum_WifiSsid", TargetWifiSsid),
                ConditionType.BatteryOrPowerState => ExpectPluggedIn
                    ? LocalizationManager.Get("CondSum_PowerPlugged")
                    : LocalizationManager.Format("CondSum_BatteryBelow", BatteryPercentThreshold),
                ConditionType.CameraOrMicActive => LocalizationManager.Format(
                    "CondSum_MediaActive",
                    LocalizationManager.GetEnumLabel(MediaKind)),
                ConditionType.PluginCondition => LocalizationManager.Format(
                    "CondSum_Plugin",
                    string.IsNullOrWhiteSpace(PluginId) ? "?" : PluginId,
                    string.IsNullOrWhiteSpace(PluginComponentId) ? "?" : PluginComponentId),
                _ => Type.ToString()
            };

            return Negate
                ? $"{LocalizationManager.Get("Sum_Cond_NegPrefix")}{core}{LocalizationManager.Get("Sum_Cond_NegSuffix")}"
                : core;
        }
    }

    public ConditionConfig Clone()
    {
        return new ConditionConfig
        {
            Type = Type,
            Negate = Negate,
            StartTime = StartTime,
            EndTime = EndTime,
            DaysOfWeek = new List<DayOfWeek>(DaysOfWeek),
            TargetProcessName = TargetProcessName,
            TargetWindowTitle = TargetWindowTitle,
            TargetTabId = TargetTabId,
            TitleMatchMode = TitleMatchMode,
            ExpectedIsIdle = ExpectedIsIdle,
            MinimumMinutes = MinimumMinutes,
            ExpectedMatchAtLeast = ExpectedMatchAtLeast,
            VariableKey = VariableKey,
            VariableScope = VariableScope,
            VariableOperator = VariableOperator,
            VariableExpectedValue = VariableExpectedValue,
            StepIdFilter = StepIdFilter,
            TargetContextProfileId = TargetContextProfileId,
            TargetContextProfileName = TargetContextProfileName,
            TargetWifiSsid = TargetWifiSsid,
            BatteryPercentThreshold = BatteryPercentThreshold,
            ExpectPluggedIn = ExpectPluggedIn,
            MediaKind = MediaKind,
            PluginId = PluginId,
            PluginComponentId = PluginComponentId,
            PluginParameters = new Dictionary<string, string>(PluginParameters, StringComparer.OrdinalIgnoreCase)
        };
    }
}
