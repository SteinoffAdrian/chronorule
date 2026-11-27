using System.Globalization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.Core.Automation;

public interface IConditionHandler
{
    ConditionType SupportedType { get; }
    bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context);
}

public sealed class ConditionEvaluator
{
    private readonly Dictionary<ConditionType, IConditionHandler> _handlers = new();

    public ConditionEvaluator(IPluginService? pluginService = null)
    {
        RegisterHandler(new TimeRangeConditionHandler());
        RegisterHandler(new DaysOfWeekConditionHandler());
        RegisterHandler(new ApplicationRunningConditionHandler());
        RegisterHandler(new ApplicationFocusedConditionHandler());
        RegisterHandler(new IdleStateConditionHandler());
        RegisterHandler(new RuleEnabledConditionHandler());
        RegisterHandler(new ContinuousActivityConditionHandler());
        RegisterHandler(new WindowTitleMatchesConditionHandler());
        RegisterHandler(new TabUniqueIdActiveConditionHandler());
        RegisterHandler(new AnyProcessRunningConditionHandler());
        RegisterHandler(new DailyActiveMinutesConditionHandler());
        RegisterHandler(new TabOpenAnywhereConditionHandler());
        RegisterHandler(new VariableMatchesConditionHandler());
        RegisterHandler(new LastStepSucceededConditionHandler());
        RegisterHandler(new ContextProfileActiveConditionHandler());
        RegisterHandler(new WifiSsidMatchesConditionHandler());
        RegisterHandler(new BatteryOrPowerStateConditionHandler());
        RegisterHandler(new CameraOrMicActiveConditionHandler());
        RegisterHandler(new PluginConditionHandler(pluginService));
    }

    public void RegisterHandler(IConditionHandler handler)
    {
        _handlers[handler.SupportedType] = handler;
    }

    public bool EvaluateAll(AutomationRule rule, AutomationContext context, out string? failedReason)
    {
        return EvaluateAllWithTrace(rule, context, out failedReason, out _);
    }

    public bool EvaluateAllWithTrace(
        AutomationRule rule,
        AutomationContext context,
        out string? failedReason,
        out List<ConditionTraceEntry> trace)
    {
        return EvaluateConditionsWithTrace(rule.Conditions, rule.ConditionMatchMode, rule, context, out failedReason, out trace);
    }

    public bool EvaluateConditionsWithTrace(
        IReadOnlyList<ConditionConfig> conditions,
        ConditionMatchMode matchMode,
        AutomationRule rule,
        AutomationContext context,
        out string? failedReason,
        out List<ConditionTraceEntry> trace)
    {
        failedReason = null;
        trace = new List<ConditionTraceEntry>();

        if (conditions.Count == 0)
        {
            return true;
        }

        if (matchMode == ConditionMatchMode.Any)
        {
            bool anyPassed = false;
            var failures = new List<string>();
            foreach (var condition in conditions)
            {
                bool passed = EvaluateSingle(condition, rule, context, out var detail, out var fail);
                trace.Add(new ConditionTraceEntry
                {
                    Summary = condition.Summary,
                    Passed = passed,
                    Negated = condition.Negate,
                    Detail = detail
                });

                if (passed)
                {
                    anyPassed = true;
                }
                else if (!string.IsNullOrWhiteSpace(fail))
                {
                    failures.Add(fail);
                }
            }

            if (anyPassed)
            {
                return true;
            }

            failedReason = failures.Count > 0
                ? $"Ninguna condición (modo O) se cumplió: {string.Join("; ", failures)}"
                : "Ninguna condición (modo O) se cumplió.";
            return false;
        }

        // ConditionMatchMode.All (evaluate all so the trace explains every condition clearly)
        bool allPassed = true;
        string? firstFail = null;
        foreach (var condition in conditions)
        {
            bool passed = EvaluateSingle(condition, rule, context, out var detail, out var fail);
            trace.Add(new ConditionTraceEntry
            {
                Summary = condition.Summary,
                Passed = passed,
                Negated = condition.Negate,
                Detail = detail
            });

            if (!passed && allPassed)
            {
                allPassed = false;
                firstFail = fail;
            }
        }

        failedReason = firstFail;
        return allPassed;
    }

    private bool EvaluateSingle(
        ConditionConfig condition,
        AutomationRule rule,
        AutomationContext context,
        out string detail,
        out string? failReason)
    {
        failReason = null;
        if (!_handlers.TryGetValue(condition.Type, out var handler))
        {
            detail = $"Tipo no registrado: {condition.Type}";
            failReason = $"Tipo de condición no registrado: {condition.Type}";
            return false;
        }

        bool rawResult = handler.Evaluate(condition, rule, context);
        bool finalResult = condition.Negate ? !rawResult : rawResult;

        detail = DescribeConditionDetail(condition, rule, context, rawResult, finalResult);
        if (!finalResult)
        {
            failReason = $"Condición no cumplida: {condition.Summary} ({detail})";
            return false;
        }

        return true;
    }

    private static string DescribeConditionDetail(
        ConditionConfig condition,
        AutomationRule rule,
        AutomationContext context,
        bool rawResult,
        bool finalResult)
    {
        var negNote = condition.Negate ? " [Negada]" : string.Empty;
        return condition.Type switch
        {
            ConditionType.TimeRange => $"Hora={context.NowLocal:HH:mm}, rango={condition.StartTime:hh\\:mm}-{condition.EndTime:hh\\:mm}{negNote}",
            ConditionType.DaysOfWeek => $"Día={context.NowLocal.DayOfWeek}{negNote}",
            ConditionType.ApplicationFocused => $"Foco={context.ForegroundWindow?.ProcessName ?? "-"} / '{context.ForegroundWindow?.WindowTitle ?? "-"}'{negNote}",
            ConditionType.WindowTitleMatches => $"Ventana='{context.ForegroundWindow?.WindowTitle ?? "-"}' [{context.ForegroundWindow?.ResolvedTabUniqueId ?? "-"}]{negNote}",
            ConditionType.VariableMatches => DescribeVariableDetail(condition, rule, context, negNote),
            ConditionType.LastStepSucceeded => $"ÚltimoEstado={context.LastStepStatus}{negNote}",
            ConditionType.IdleState => $"Inactivo={context.IsUserIdle} (esperado={condition.ExpectedIsIdle}){negNote}",
            ConditionType.ContinuousActivityMinutes => $"Continuo={(int)context.ContinuousActivity.TotalMinutes}m (mín={condition.MinimumMinutes}m){negNote}",
            ConditionType.DailyActiveMinutes => $"Hoy={(int)context.DailyActiveDuration.TotalMinutes}m (ref={condition.MinimumMinutes}m){negNote}",
            ConditionType.ContextProfileActive => $"Perfil='{context.ActiveContextProfileName}' (esperado='{(string.IsNullOrWhiteSpace(condition.TargetContextProfileName) ? condition.TargetContextProfileId?.ToString() : condition.TargetContextProfileName)}'){negNote}",
            ConditionType.WifiSsidMatches => $"Wi-Fi='{(context.IsWifiConnected ? context.CurrentWifiSsid : "<desconectado>")}' (esperado='{condition.TargetWifiSsid}'){negNote}",
            ConditionType.BatteryOrPowerState => $"Batería={context.IsOnBattery} ({context.BatteryPercent}%){negNote}",
            ConditionType.CameraOrMicActive => $"Cámara={context.IsCameraActive}, Mic={context.IsMicrophoneActive} ({condition.MediaKind}){negNote}",
            ConditionType.PluginCondition => $"Plugin={condition.PluginId}.{condition.PluginComponentId} ({(finalResult ? "OK" : "False")}){negNote}",
            _ => $"{(finalResult ? "Cumplida" : "No cumplida")} (base={rawResult}){negNote}"
        };
    }

    private static string DescribeVariableDetail(ConditionConfig condition, AutomationRule rule, AutomationContext context, string negNote)
    {
        var val = VariableMatchesConditionHandler.ResolveVariableValue(condition, rule.Id, context) ?? "<sin definir>";
        var expected = PlaceholderExpander.Expand(condition.VariableExpectedValue, context, rule.Name);
        return $"{condition.VariableScope}.{condition.VariableKey}='{val}' {condition.VariableOperator} '{expected}'{negNote}";
    }
}

internal sealed class TimeRangeConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.TimeRange;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        var current = context.NowLocal.TimeOfDay;
        if (condition.StartTime <= condition.EndTime)
        {
            return current >= condition.StartTime && current <= condition.EndTime;
        }

        return current >= condition.StartTime || current <= condition.EndTime;
    }
}

internal sealed class DaysOfWeekConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.DaysOfWeek;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        return condition.DaysOfWeek.Contains(context.NowLocal.DayOfWeek);
    }
}

internal sealed class ApplicationRunningConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.ApplicationRunning;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (string.IsNullOrWhiteSpace(condition.TargetProcessName))
        {
            return false;
        }

        var normalized = SecurityGuard.NormalizeProcessName(condition.TargetProcessName);
        return context.RunningProcesses.Contains(normalized, StringComparer.OrdinalIgnoreCase);
    }
}

internal sealed class ApplicationFocusedConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.ApplicationFocused;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (context.ForegroundWindow is null)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(condition.TargetWindowTitle) || !string.IsNullOrWhiteSpace(condition.TargetTabId))
        {
            return TextMatchHelper.MatchesWindowFilter(
                context.ForegroundWindow.ProcessName,
                context.ForegroundWindow.WindowTitle,
                context.ForegroundWindow.ResolvedTabUniqueId,
                condition.TargetProcessName,
                condition.TargetWindowTitle,
                condition.TargetTabId,
                condition.TitleMatchMode);
        }

        if (string.IsNullOrWhiteSpace(condition.TargetProcessName))
        {
            return false;
        }

        var normalized = SecurityGuard.NormalizeProcessName(condition.TargetProcessName);
        return string.Equals(context.ForegroundWindow.ProcessName, normalized, StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class IdleStateConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.IdleState;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        return context.IsUserIdle == condition.ExpectedIsIdle;
    }
}

internal sealed class RuleEnabledConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.RuleEnabled;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        return rule.IsEnabled;
    }
}

internal sealed class ContinuousActivityConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.ContinuousActivityMinutes;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        return context.ContinuousActivity.TotalMinutes >= condition.MinimumMinutes;
    }
}

internal sealed class WindowTitleMatchesConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.WindowTitleMatches;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (context.ForegroundWindow is null)
        {
            return false;
        }

        return TextMatchHelper.MatchesWindowFilter(
            context.ForegroundWindow.ProcessName,
            context.ForegroundWindow.WindowTitle,
            context.ForegroundWindow.ResolvedTabUniqueId,
            condition.TargetProcessName,
            condition.TargetWindowTitle,
            condition.TargetTabId,
            condition.TitleMatchMode);
    }
}

internal sealed class TabUniqueIdActiveConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.TabUniqueIdActive;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (string.IsNullOrWhiteSpace(condition.TargetTabId) || context.ForegroundWindow is null)
        {
            return false;
        }

        return string.Equals(
            context.ForegroundWindow.ResolvedTabUniqueId,
            condition.TargetTabId.Trim(),
            StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class AnyProcessRunningConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.AnyProcessRunning;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (string.IsNullOrWhiteSpace(condition.TargetProcessName))
        {
            return false;
        }

        var parts = condition.TargetProcessName
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var part in parts)
        {
            var normalized = SecurityGuard.NormalizeProcessName(part);
            if (context.RunningProcesses.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}

internal sealed class DailyActiveMinutesConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.DailyActiveMinutes;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        double mins = context.DailyActiveDuration.TotalMinutes;
        return condition.ExpectedMatchAtLeast
            ? mins >= condition.MinimumMinutes
            : mins <= condition.MinimumMinutes;
    }
}

internal sealed class TabOpenAnywhereConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.TabOpenAnywhere;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        foreach (var win in context.OpenWindows)
        {
            if (TextMatchHelper.MatchesWindowFilter(
                win.ProcessName,
                win.WindowTitle,
                win.TabUniqueId,
                condition.TargetProcessName,
                condition.TargetWindowTitle,
                condition.TargetTabId,
                condition.TitleMatchMode))
            {
                return true;
            }
        }

        if (context.ForegroundWindow is not null &&
            TextMatchHelper.MatchesWindowFilter(
                context.ForegroundWindow.ProcessName,
                context.ForegroundWindow.WindowTitle,
                context.ForegroundWindow.ResolvedTabUniqueId,
                condition.TargetProcessName,
                condition.TargetWindowTitle,
                condition.TargetTabId,
                condition.TitleMatchMode))
        {
            return true;
        }

        return false;
    }
}

internal sealed class VariableMatchesConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.VariableMatches;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (string.IsNullOrWhiteSpace(condition.VariableKey))
        {
            return false;
        }

        var actualRaw = ResolveVariableValue(condition, rule.Id, context);
        var actual = actualRaw ?? string.Empty;
        var expected = PlaceholderExpander.Expand(condition.VariableExpectedValue, context, rule.Name);

        switch (condition.VariableOperator)
        {
            case VariableCompareOperator.IsEmpty:
                return string.IsNullOrWhiteSpace(actualRaw);

            case VariableCompareOperator.IsNotEmpty:
                return !string.IsNullOrWhiteSpace(actualRaw);

            case VariableCompareOperator.IsTrue:
                return ParseBool(actualRaw);

            case VariableCompareOperator.IsFalse:
                return !ParseBool(actualRaw);

            case VariableCompareOperator.Contains:
                return actual.Contains(expected, StringComparison.OrdinalIgnoreCase);

            case VariableCompareOperator.NotEquals:
                if (TryParseNumber(actual, out double neA) && TryParseNumber(expected, out double neB))
                {
                    return Math.Abs(neA - neB) > 1e-9;
                }
                return !string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);

            case VariableCompareOperator.GreaterThan:
                if (TryParseNumber(actual, out double gtA) && TryParseNumber(expected, out double gtB))
                {
                    return gtA > gtB;
                }
                return string.Compare(actual, expected, StringComparison.OrdinalIgnoreCase) > 0;

            case VariableCompareOperator.LessThan:
                if (TryParseNumber(actual, out double ltA) && TryParseNumber(expected, out double ltB))
                {
                    return ltA < ltB;
                }
                return string.Compare(actual, expected, StringComparison.OrdinalIgnoreCase) < 0;

            case VariableCompareOperator.Equals:
            default:
                if (TryParseNumber(actual, out double eqA) && TryParseNumber(expected, out double eqB))
                {
                    return Math.Abs(eqA - eqB) <= 1e-9;
                }
                return string.Equals(actual.Trim(), expected.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    internal static string? ResolveVariableValue(ConditionConfig condition, Guid ruleId, AutomationContext context)
    {
        if (context.VariableService is null || string.IsNullOrWhiteSpace(condition.VariableKey))
        {
            return null;
        }

        var snap = context.VariableService.GetSnapshot(ruleId);
        var prefix = condition.VariableScope switch
        {
            VariableScope.Daily => "daily",
            VariableScope.Rule => "rulevar",
            _ => "global"
        };

        return snap.TryGetValue($"{prefix}.{condition.VariableKey.Trim()}", out var val) ? val : null;
    }

    private static bool TryParseNumber(string? raw, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return double.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static bool ParseBool(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "si", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "sí", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "yes", StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed class LastStepSucceededConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.LastStepSucceeded;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (!string.IsNullOrWhiteSpace(condition.StepIdFilter))
        {
            if (context.StepOutputs.TryGetValue(condition.StepIdFilter.Trim(), out var stepDict) &&
                stepDict.TryGetValue("succeeded", out var val))
            {
                return string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        return context.LastStepSucceeded;
    }
}

internal sealed class ContextProfileActiveConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.ContextProfileActive;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (condition.TargetContextProfileId.HasValue && condition.TargetContextProfileId.Value != Guid.Empty)
        {
            return context.ActiveContextProfileId == condition.TargetContextProfileId.Value;
        }

        if (!string.IsNullOrWhiteSpace(condition.TargetContextProfileName))
        {
            return string.Equals(
                context.ActiveContextProfileName.Trim(),
                condition.TargetContextProfileName.Trim(),
                StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}

internal sealed class WifiSsidMatchesConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.WifiSsidMatches;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (!context.IsWifiConnected || string.IsNullOrWhiteSpace(context.CurrentWifiSsid))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(condition.TargetWifiSsid))
        {
            return false;
        }

        var patterns = condition.TargetWifiSsid
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return patterns.Any(p => string.Equals(p, context.CurrentWifiSsid.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}

internal sealed class BatteryOrPowerStateConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.BatteryOrPowerState;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (condition.ExpectPluggedIn)
        {
            return !context.IsOnBattery;
        }

        return context.IsOnBattery
            && context.BatteryPercent >= 0
            && context.BatteryPercent <= Math.Clamp(condition.BatteryPercentThreshold, 1, 100);
    }
}

internal sealed class CameraOrMicActiveConditionHandler : IConditionHandler
{
    public ConditionType SupportedType => ConditionType.CameraOrMicActive;

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        return condition.MediaKind switch
        {
            MediaDeviceKind.Camera => context.IsCameraActive,
            MediaDeviceKind.Microphone => context.IsMicrophoneActive,
            _ => context.IsCameraActive || context.IsMicrophoneActive
        };
    }
}

internal sealed class PluginConditionHandler : IConditionHandler
{
    private readonly IPluginService? _pluginService;

    public ConditionType SupportedType => ConditionType.PluginCondition;

    public PluginConditionHandler(IPluginService? pluginService)
    {
        _pluginService = pluginService;
    }

    public bool Evaluate(ConditionConfig condition, AutomationRule rule, AutomationContext context)
    {
        if (_pluginService is null ||
            string.IsNullOrWhiteSpace(condition.PluginId) ||
            string.IsNullOrWhiteSpace(condition.PluginComponentId))
        {
            return false;
        }

        var snapshot = context.VariableService?.GetSnapshot(rule.Id);
        return _pluginService.EvaluatePluginCondition(
            condition,
            rule,
            snapshot,
            context.ForegroundWindow?.ProcessName ?? context.TriggerProcessName,
            context.ForegroundWindow?.WindowTitle ?? context.TriggerWindow?.WindowTitle);
    }
}
