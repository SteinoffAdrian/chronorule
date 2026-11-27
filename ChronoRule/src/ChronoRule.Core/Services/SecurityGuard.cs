using System.Collections.Concurrent;
using System.IO;
using System.Text.RegularExpressions;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed record SecurityValidationResult(bool IsValid, string? ErrorMessage = null, ConfirmationRiskLevel RiskLevel = ConfirmationRiskLevel.Normal);

public sealed class SecurityGuard
{
    private static readonly HashSet<string> ProtectedSystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "csrss", "lsass", "smss", "wininit", "winlogon", "services", "svchost",
        "dwm", "explorer", "system", "registry", "fontdrvhost", "chronorule.app"
    };

    private static readonly Regex[] BlockedCommandPatterns =
    {
        new(@"\bformat(\.com|\.exe)?\s+[a-zA-Z]:", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bdiskpart\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bbcdedit\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\breg\s+delete\s+hklm\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\b(del|erase|rmdir|rd)\s+.*[/\\]\s*[a-zA-Z]:\\", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bshutdown\s+/[srpf]", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"\bcipher\s+/w", RegexOptions.IgnoreCase | RegexOptions.Compiled)
    };

    private readonly ConcurrentDictionary<Guid, DateTime> _lastRuleTriggerUtc = new();
    private readonly object _rateLimitLock = new();
    private readonly Queue<DateTime> _notificationTimestampsUtc = new();
    private readonly Queue<DateTime> _ruleExecutionTimestampsUtc = new();

    public SecurityValidationResult ValidateRule(AutomationRule rule)
    {
        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_RuleNameRequired"));
        }

        if (rule.CooldownSeconds < 0 || rule.CooldownSeconds > 86400)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_CooldownRange"));
        }

        if (rule.Priority < 0 || rule.Priority > 100)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_PriorityRange"));
        }

        if (rule.Actions.Count == 0 && rule.FlowSteps.Count == 0)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_ActionRequired"));
        }

        if (rule.Trigger.Type is TriggerType.ApplicationStarted or TriggerType.ApplicationClosed)
        {
            if (string.IsNullOrWhiteSpace(rule.Trigger.TargetProcessName))
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Sec_TriggerProcRequired"));
            }
        }

        if (rule.Trigger.Type == TriggerType.ApplicationFocused)
        {
            if (string.IsNullOrWhiteSpace(rule.Trigger.TargetProcessName) &&
                string.IsNullOrWhiteSpace(rule.Trigger.TargetWindowTitle) &&
                string.IsNullOrWhiteSpace(rule.Trigger.TargetTabId))
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Sec_TriggerProcOrTabRequired"));
            }
        }

        if (rule.Trigger.Type is TriggerType.TabFocused or TriggerType.WindowTitleClosed)
        {
            if (string.IsNullOrWhiteSpace(rule.Trigger.TargetWindowTitle) &&
                string.IsNullOrWhiteSpace(rule.Trigger.TargetTabId) &&
                string.IsNullOrWhiteSpace(rule.Trigger.TargetProcessName))
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Sec_TriggerTabRequired"));
            }
        }

        if (rule.Trigger.Type is TriggerType.IdleTimeReached or TriggerType.ContinuousActivityReached or TriggerType.DailyActiveReached)
        {
            if (rule.Trigger.ThresholdMinutes < 1 || rule.Trigger.ThresholdMinutes > 1440)
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Sec_ThresholdRange"));
            }
        }

        if (rule.Trigger.Type == TriggerType.PeriodicInterval)
        {
            if (rule.Trigger.IntervalMinutes < 1 || rule.Trigger.IntervalMinutes > 1440)
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Sec_IntervalRange"));
            }
        }

        if (rule.Trigger.Type == TriggerType.WatchedFolderFileCreated)
        {
            var folderCheck = ValidateFolderPath(rule.Trigger.WatchedFolderPath);
            if (!folderCheck.IsValid)
            {
                return folderCheck;
            }
        }

        if (rule.Trigger.Type == TriggerType.WifiChanged &&
            rule.Trigger.WifiMode == WifiTriggerMode.SpecificSsid &&
            string.IsNullOrWhiteSpace(rule.Trigger.TargetWifiSsid))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_WifiSsidRequired"));
        }

        if (rule.Trigger.Type == TriggerType.BatteryLowOrPowerChanged &&
            !rule.Trigger.RequirePluggedIn &&
            (rule.Trigger.BatteryPercentThreshold < 5 || rule.Trigger.BatteryPercentThreshold > 95))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_PercentRange"));
        }

        if (rule.Trigger.Type == TriggerType.PluginEvent &&
            (string.IsNullOrWhiteSpace(rule.Trigger.PluginId) || string.IsNullOrWhiteSpace(rule.Trigger.PluginComponentId)))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_PluginRequired"));
        }

        foreach (var action in rule.Actions)
        {
            var actionCheck = ValidateActionDefinition(action, allowCustomCommands: true, rule.Id);
            if (!actionCheck.IsValid)
            {
                return actionCheck;
            }
        }

        if (rule.FlowSteps.Count > 0)
        {
            var flowCheck = ValidateFlowSteps(rule.FlowSteps, rule.Id, depth: 0);
            if (!flowCheck.IsValid)
            {
                return flowCheck;
            }
        }

        foreach (var finallyAction in rule.FinallyActions)
        {
            var finallyCheck = ValidateActionDefinition(finallyAction, allowCustomCommands: true, rule.Id);
            if (!finallyCheck.IsValid)
            {
                return finallyCheck;
            }
        }

        return new SecurityValidationResult(true);
    }

    private SecurityValidationResult ValidateFlowSteps(IReadOnlyList<FlowStep> steps, Guid ownerRuleId, int depth)
    {
        if (depth > 6)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FlowTooDeep"));
        }

        foreach (var step in steps)
        {
            if (step.RetryCount < 0 || step.RetryCount > 5)
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Sec_RetryRange"));
            }

            if (step.StepType == FlowStepType.Action)
            {
                if (step.Action is null)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FlowActionMissing"));
                }

                var actionCheck = ValidateActionDefinition(step.Action, allowCustomCommands: true, ownerRuleId);
                if (!actionCheck.IsValid)
                {
                    return actionCheck;
                }
            }
            else if (step.StepType == FlowStepType.LoopUntil)
            {
                if (step.MaxIterations < 1 || step.MaxIterations > 50)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_LoopMaxRange"));
                }
            }
            else if (step.StepType == FlowStepType.WaitForCondition)
            {
                if (step.WaitTimeoutSeconds < 1 || step.WaitTimeoutSeconds > 3600)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_WaitRange"));
                }
            }

            if (step.FallbackAction is not null)
            {
                var fbCheck = ValidateActionDefinition(step.FallbackAction, allowCustomCommands: true, ownerRuleId);
                if (!fbCheck.IsValid)
                {
                    return fbCheck;
                }
            }

            if (step.ThenSteps.Count > 0)
            {
                var r = ValidateFlowSteps(step.ThenSteps, ownerRuleId, depth + 1);
                if (!r.IsValid) return r;
            }
            if (step.ElseSteps.Count > 0)
            {
                var r = ValidateFlowSteps(step.ElseSteps, ownerRuleId, depth + 1);
                if (!r.IsValid) return r;
            }
            foreach (var branch in step.ParallelBranches)
            {
                if (branch.Count > 0)
                {
                    var r = ValidateFlowSteps(branch, ownerRuleId, depth + 1);
                    if (!r.IsValid) return r;
                }
            }
        }

        return new SecurityValidationResult(true);
    }

    public SecurityValidationResult ValidateActionDefinition(ActionConfig action, bool allowCustomCommands, Guid? ownerRuleId = null)
    {
        switch (action.Type)
        {
            case ActionType.OpenApplication:
                return ValidateExecutablePath(action.ExecutablePathOrProcess);

            case ActionType.CloseApplication:
                return ValidateCloseProcessTarget(action.ExecutablePathOrProcess, action.AllowForceKillOnTimeout);

            case ActionType.OpenFolder:
                return ValidateFolderPath(action.FolderPath);

            case ActionType.OpenUrl:
                return ValidateUrl(action.Url);

            case ActionType.ShowNotification:
                if (string.IsNullOrWhiteSpace(action.NotificationTitle) && string.IsNullOrWhiteSpace(action.NotificationMessage))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_NotifRequired"));
                }
                return new SecurityValidationResult(true);

            case ActionType.WaitDelay:
                if (action.DelaySeconds < 1 || action.DelaySeconds > 3600)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_WaitRange"));
                }
                return new SecurityValidationResult(true);

            case ActionType.CustomCommand:
                return ValidateCustomCommand(action.CommandText, allowCustomCommands);

            case ActionType.FocusWindow:
            case ActionType.MinimizeWindow:
            case ActionType.MaximizeWindow:
            case ActionType.CloseWindowByTitle:
                if (string.IsNullOrWhiteSpace(action.TargetTabId) &&
                    string.IsNullOrWhiteSpace(action.TargetWindowTitle) &&
                    string.IsNullOrWhiteSpace(action.ExecutablePathOrProcess))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_WindowTargetRequired"));
                }
                if (action.Type == ActionType.CloseWindowByTitle &&
                    !string.IsNullOrWhiteSpace(action.ExecutablePathOrProcess) &&
                    IsProtectedProcess(action.ExecutablePathOrProcess))
                {
                    return new SecurityValidationResult(
                        false,
                        LocalizationManager.Format("Sec_CloseProcProtected", NormalizeProcessName(action.ExecutablePathOrProcess)));
                }
                return new SecurityValidationResult(true);

            case ActionType.CopyToClipboard:
                if (string.IsNullOrWhiteSpace(action.ClipboardText))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_ClipboardRequired"));
                }
                return new SecurityValidationResult(true);

            case ActionType.WriteNoteToFile:
                if (string.IsNullOrWhiteSpace(action.NoteContent))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_NoteRequired"));
                }
                return new SecurityValidationResult(true);

            case ActionType.PlaySystemSound:
                return new SecurityValidationResult(true);

            case ActionType.TriggerRule:
                if (!action.TargetRuleId.HasValue || action.TargetRuleId.Value == Guid.Empty)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_TargetRuleRequired"));
                }
                if (ownerRuleId.HasValue && action.TargetRuleId.Value == ownerRuleId.Value)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_TargetRuleSelf"));
                }
                return new SecurityValidationResult(true);

            case ActionType.SetVariable:
            case ActionType.IncrementCounter:
                if (string.IsNullOrWhiteSpace(action.VariableKey) || ContainsInvalidControlChars(action.VariableKey))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_VarKeyRequired"));
                }
                return new SecurityValidationResult(true);

            case ActionType.ResetDailyState:
                return new SecurityValidationResult(true);

            case ActionType.SetSystemVolume:
                if (action.VolumePercent < 0 || action.VolumePercent > 100)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_PercentRange"));
                }
                return new SecurityValidationResult(true);

            case ActionType.SetScreenBrightness:
                if (action.BrightnessPercent < 0 || action.BrightnessPercent > 100)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_PercentRange"));
                }
                return new SecurityValidationResult(true);

            case ActionType.LockWorkstation:
            case ActionType.SetPowerPlan:
            case ActionType.SetFocusAssistMode:
            case ActionType.SwitchVirtualDesktop:
            case ActionType.ArrangeWindowsGrid:
            case ActionType.ResizeWindowByProfile:
            case ActionType.CopyDailyStatsToClipboard:
            case ActionType.CaptureWindowScreenshot:
                return new SecurityValidationResult(true);

            case ActionType.SuspendSystem:
                return new SecurityValidationResult(true, RiskLevel: ConfirmationRiskLevel.Destructive);

            case ActionType.MoveWindowToMonitor:
                if (action.TargetMonitorIndex < 1 || action.TargetMonitorIndex > 16)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_MonitorIndexRange"));
                }
                return new SecurityValidationResult(true);

            case ActionType.ToggleWindowAlwaysOnTop:
                if (string.IsNullOrWhiteSpace(action.TargetTabId) &&
                    string.IsNullOrWhiteSpace(action.TargetWindowTitle) &&
                    string.IsNullOrWhiteSpace(action.ExecutablePathOrProcess))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_WindowTargetRequired"));
                }
                return new SecurityValidationResult(true);

            case ActionType.MoveFile:
            case ActionType.CopyFile:
                return ValidateFileTransferPaths(action.SourceFilePath, action.DestinationPath);

            case ActionType.RenameFile:
                if (!ValidateSafeFileOrFolderPath(action.SourceFilePath) || string.IsNullOrWhiteSpace(action.RenamePattern) || ContainsInvalidControlChars(action.RenamePattern))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FilePathInvalid"));
                }
                return new SecurityValidationResult(true);

            case ActionType.OrganizeFolderByRules:
            case ActionType.CreateDailyFolder:
                if (!ValidateSafeFileOrFolderPath(action.FolderPath))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FilePathInvalid"));
                }
                return new SecurityValidationResult(true);

            case ActionType.CleanTempFiles:
                if (action.CleanMaxAgeHours < 1 || action.CleanMaxAgeHours > 8760)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_CleanHoursRange"));
                }
                if (!string.IsNullOrWhiteSpace(action.FolderPath) && !ValidateSafeFileOrFolderPath(action.FolderPath))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FilePathInvalid"));
                }
                return new SecurityValidationResult(true, RiskLevel: ConfirmationRiskLevel.Destructive);

            case ActionType.ManageVpnConnection:
                if (string.IsNullOrWhiteSpace(action.VpnName) || !Regex.IsMatch(action.VpnName.Trim(), @"^[A-Za-z0-9 _.\-()]{1,80}$"))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_VpnNameInvalid"));
                }
                return new SecurityValidationResult(true, RiskLevel: ConfirmationRiskLevel.Elevated);

            case ActionType.BlockSiteTemporarily:
                if (!ValidateDomainList(action.BlockedDomains))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_DomainsInvalid"));
                }
                if (action.BlockDurationMinutes < 1 || action.BlockDurationMinutes > 1440)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_IntervalRange"));
                }
                return new SecurityValidationResult(true, RiskLevel: ConfirmationRiskLevel.Elevated);

            case ActionType.SendWebhook:
                return ValidateUrl(action.WebhookUrl);

            case ActionType.SendEmailSummary:
                if (string.IsNullOrWhiteSpace(action.EmailRecipient) ||
                    !Regex.IsMatch(action.EmailRecipient.Trim(), @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_EmailInvalid"));
                }
                return new SecurityValidationResult(true);

            case ActionType.WriteCalendarEvent:
                if (string.IsNullOrWhiteSpace(action.CalendarEventTitle) || action.CalendarDurationMinutes < 5 || action.CalendarDurationMinutes > 1440)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_CalendarInvalid"));
                }
                return new SecurityValidationResult(true);

            case ActionType.WriteDailyJournalTemplate:
                if (string.IsNullOrWhiteSpace(action.NoteContent))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_NoteRequired"));
                }
                return new SecurityValidationResult(true);

            case ActionType.SwitchContextProfile:
                if ((!action.TargetContextProfileId.HasValue || action.TargetContextProfileId.Value == Guid.Empty) &&
                    string.IsNullOrWhiteSpace(action.TargetContextProfileName))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_ProfileRequired"));
                }
                return new SecurityValidationResult(true);

            case ActionType.PluginAction:
                if (string.IsNullOrWhiteSpace(action.PluginId) || string.IsNullOrWhiteSpace(action.PluginComponentId))
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Sec_PluginRequired"));
                }
                return new SecurityValidationResult(true, RiskLevel: ConfirmationRiskLevel.Elevated);

            default:
                return new SecurityValidationResult(false, LocalizationManager.Format("Sec_UnsupportedAction", action.Type));
        }
    }

    private static SecurityValidationResult ValidateFileTransferPaths(string source, string dest)
    {
        if (!ValidateSafeFileOrFolderPath(source) || !ValidateSafeFileOrFolderPath(dest))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FilePathInvalid"));
        }
        return new SecurityValidationResult(true);
    }

    public static bool ValidateSafeFileOrFolderPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || ContainsInvalidControlChars(rawPath))
        {
            return false;
        }

        var trimmed = rawPath.Trim().Trim('"');
        if (trimmed.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var full = Path.GetFullPath(trimmed);
            var root = Path.GetPathRoot(full);
            if (string.Equals(full.TrimEnd('\\'), root?.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            var sysDir = Environment.GetFolderPath(Environment.SpecialFolder.System);
            if ((!string.IsNullOrWhiteSpace(winDir) && full.StartsWith(winDir, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(sysDir) && full.StartsWith(sysDir, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ValidateDomainList(string? rawDomains)
    {
        if (string.IsNullOrWhiteSpace(rawDomains))
        {
            return false;
        }

        var parts = rawDomains.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0 || parts.Length > 25)
        {
            return false;
        }

        return parts.All(d => Regex.IsMatch(d, @"^(?=.{3,120}$)[a-zA-Z0-9-]+(\.[a-zA-Z0-9-]+)+$"));
    }

    public SecurityValidationResult ValidateRuleGraphCycles(AutomationRule candidate, IReadOnlyList<AutomationRule> existingRules)
    {
        var adjacency = new Dictionary<Guid, List<Guid>>();
        var names = new Dictionary<Guid, string>();

        foreach (var r in existingRules)
        {
            if (r.Id == candidate.Id) continue;
            names[r.Id] = r.Name;
            adjacency[r.Id] = CollectTriggeredRuleIds(r).ToList();
        }

        names[candidate.Id] = candidate.Name;
        adjacency[candidate.Id] = CollectTriggeredRuleIds(candidate).ToList();

        var state = new Dictionary<Guid, int>(); // 0=unvisited, 1=visiting, 2=done
        bool HasCycle(Guid node, out string? cycleName)
        {
            state[node] = 1;
            if (adjacency.TryGetValue(node, out var neighbors))
            {
                foreach (var next in neighbors)
                {
                    state.TryGetValue(next, out int st);
                    if (st == 1)
                    {
                        cycleName = names.TryGetValue(next, out var nm) ? nm : next.ToString();
                        return true;
                    }
                    if (st == 0 && HasCycle(next, out cycleName))
                    {
                        return true;
                    }
                }
            }
            state[node] = 2;
            cycleName = null;
            return false;
        }

        foreach (var id in adjacency.Keys)
        {
            if (!state.TryGetValue(id, out int st) || st == 0)
            {
                if (HasCycle(id, out var cycleName))
                {
                    return new SecurityValidationResult(
                        false,
                        LocalizationManager.Format("Sec_RuleCycleDetected", cycleName ?? string.Empty));
                }
            }
        }

        return new SecurityValidationResult(true);
    }

    public static bool IsInQuietHours(AppSettings settings, DateTime nowLocal)
    {
        if (!settings.QuietHoursEnabled)
        {
            return false;
        }

        if (!TimeSpan.TryParseExact(settings.QuietHoursStart, @"hh\:mm", null, out var start) &&
            !TimeSpan.TryParse(settings.QuietHoursStart, out start))
        {
            return false;
        }

        if (!TimeSpan.TryParseExact(settings.QuietHoursEnd, @"hh\:mm", null, out var end) &&
            !TimeSpan.TryParse(settings.QuietHoursEnd, out end))
        {
            return false;
        }

        if (start == end)
        {
            return false;
        }

        var current = nowLocal.TimeOfDay;
        return start < end
            ? current >= start && current < end
            : current >= start || current < end;
    }

    public bool TryAcquireNotificationSlot(int maxPerHour, DateTime nowUtc)
    {
        if (maxPerHour <= 0)
        {
            return true;
        }

        lock (_rateLimitLock)
        {
            var cutoff = nowUtc.AddHours(-1);
            while (_notificationTimestampsUtc.Count > 0 && _notificationTimestampsUtc.Peek() < cutoff)
            {
                _notificationTimestampsUtc.Dequeue();
            }

            if (_notificationTimestampsUtc.Count >= maxPerHour)
            {
                return false;
            }

            _notificationTimestampsUtc.Enqueue(nowUtc);
            return true;
        }
    }

    public bool TryAcquireRuleExecutionSlot(int maxPerMinute, DateTime nowUtc)
    {
        if (maxPerMinute <= 0)
        {
            return true;
        }

        lock (_rateLimitLock)
        {
            var cutoff = nowUtc.AddMinutes(-1);
            while (_ruleExecutionTimestampsUtc.Count > 0 && _ruleExecutionTimestampsUtc.Peek() < cutoff)
            {
                _ruleExecutionTimestampsUtc.Dequeue();
            }

            if (_ruleExecutionTimestampsUtc.Count >= maxPerMinute)
            {
                return false;
            }

            _ruleExecutionTimestampsUtc.Enqueue(nowUtc);
            return true;
        }
    }

    private static IEnumerable<Guid> CollectTriggeredRuleIds(AutomationRule rule)
    {
        foreach (var action in rule.Actions)
        {
            if (action.Type == ActionType.TriggerRule && action.TargetRuleId.HasValue)
            {
                yield return action.TargetRuleId.Value;
            }
        }
        foreach (var action in rule.FinallyActions)
        {
            if (action.Type == ActionType.TriggerRule && action.TargetRuleId.HasValue)
            {
                yield return action.TargetRuleId.Value;
            }
        }
        foreach (var id in CollectFromFlowSteps(rule.FlowSteps))
        {
            yield return id;
        }
    }

    private static IEnumerable<Guid> CollectFromFlowSteps(IEnumerable<FlowStep> steps)
    {
        foreach (var step in steps)
        {
            if (step.Action?.Type == ActionType.TriggerRule && step.Action.TargetRuleId.HasValue)
            {
                yield return step.Action.TargetRuleId.Value;
            }
            if (step.FallbackAction?.Type == ActionType.TriggerRule && step.FallbackAction.TargetRuleId.HasValue)
            {
                yield return step.FallbackAction.TargetRuleId.Value;
            }
            foreach (var id in CollectFromFlowSteps(step.ThenSteps)) yield return id;
            foreach (var id in CollectFromFlowSteps(step.ElseSteps)) yield return id;
            foreach (var branch in step.ParallelBranches)
            {
                foreach (var id in CollectFromFlowSteps(branch)) yield return id;
            }
        }
    }

    public static bool IsProtectedProcess(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return false;
        return ProtectedSystemProcesses.Contains(NormalizeProcessName(processName));
    }

    public SecurityValidationResult ValidateExecutablePath(string pathOrApp)
    {
        if (string.IsNullOrWhiteSpace(pathOrApp))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_ExeRequired"));
        }

        if (ContainsInvalidControlChars(pathOrApp))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_ExeInvalidChars"));
        }

        var trimmed = pathOrApp.Trim().Trim('"');
        if (trimmed.Contains("&&") || trimmed.Contains("||") || trimmed.Contains('|') || trimmed.Contains(';'))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_ExeShellOps"));
        }

        return new SecurityValidationResult(true);
    }

    public SecurityValidationResult ValidateCloseProcessTarget(string processName, bool allowForceKill)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_CloseProcRequired"));
        }

        var normalized = NormalizeProcessName(processName);
        if (ProtectedSystemProcesses.Contains(normalized))
        {
            return new SecurityValidationResult(
                false,
                LocalizationManager.Format("Sec_CloseProcProtected", normalized));
        }

        var risk = allowForceKill ? ConfirmationRiskLevel.Destructive : ConfirmationRiskLevel.Normal;
        return new SecurityValidationResult(true, null, risk);
    }

    public SecurityValidationResult ValidateFolderPath(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || ContainsInvalidControlChars(folderPath))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FolderInvalid"));
        }

        var invalidChars = Path.GetInvalidPathChars();
        if (folderPath.IndexOfAny(invalidChars) >= 0)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_FolderInvalidChars"));
        }

        return new SecurityValidationResult(true);
    }

    public SecurityValidationResult ValidateUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || ContainsInvalidControlChars(url))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_UrlEmpty"));
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_UrlScheme"));
        }

        return new SecurityValidationResult(true);
    }

    public SecurityValidationResult ValidateCustomCommand(string commandText, bool allowCustomCommands)
    {
        if (!allowCustomCommands)
        {
            return new SecurityValidationResult(
                false,
                LocalizationManager.Get("Sec_CmdDisabled"),
                ConfirmationRiskLevel.Destructive);
        }

        if (string.IsNullOrWhiteSpace(commandText))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_CmdEmpty"));
        }

        if (ContainsInvalidControlChars(commandText) || commandText.Length > 2000)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_CmdTooLong"));
        }

        foreach (var pattern in BlockedCommandPatterns)
        {
            if (pattern.IsMatch(commandText))
            {
                return new SecurityValidationResult(
                    false,
                    LocalizationManager.Get("Sec_CmdBlocked"),
                    ConfirmationRiskLevel.Destructive);
            }
        }

        return new SecurityValidationResult(true, null, ConfirmationRiskLevel.Elevated);
    }

    public bool IsCooldownActive(Guid ruleId, int cooldownSeconds, DateTime nowUtc, out TimeSpan remaining)
    {
        remaining = TimeSpan.Zero;
        if (cooldownSeconds <= 0)
        {
            return false;
        }

        if (_lastRuleTriggerUtc.TryGetValue(ruleId, out var lastRun))
        {
            var elapsed = nowUtc - lastRun;
            var required = TimeSpan.FromSeconds(cooldownSeconds);
            if (elapsed < required)
            {
                remaining = required - elapsed;
                return true;
            }
        }

        return false;
    }

    public void MarkRuleTriggered(Guid ruleId, DateTime nowUtc)
    {
        _lastRuleTriggerUtc[ruleId] = nowUtc;
    }

    public static string NormalizeProcessName(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(trimmed)
            : trimmed;
    }

    private static bool ContainsInvalidControlChars(string input)
    {
        return input.Any(c => c == '\0' || (char.IsControl(c) && c != '\t'));
    }

    public PackageSecuritySummary AnalyzePackageSecurity(ShareableRulePackage package)
    {
        var summary = new PackageSecuritySummary();
        var rules = new List<AutomationRule>();
        if (package.Rule is not null)
        {
            rules.Add(package.Rule);
        }
        if (package.LinkedRules.Count > 0)
        {
            rules.AddRange(package.LinkedRules);
        }

        summary.TotalRuleCount = rules.Count;
        foreach (var rule in rules)
        {
            var single = AnalyzeRuleSecurity(rule);
            summary.CustomCommandCount += single.CustomCommandCount;
            summary.OpenUrlCount += single.OpenUrlCount;
            summary.CloseAppOrWindowCount += single.CloseAppOrWindowCount;
            summary.FileOperationCount += single.FileOperationCount;
            summary.NetworkChangeCount += single.NetworkChangeCount;
            summary.SystemPowerCount += single.SystemPowerCount;
            summary.CommunicationCount += single.CommunicationCount;
            summary.PluginActionCount += single.PluginActionCount;
            summary.TotalActionCount += single.TotalActionCount;

            if (single.MaxRiskLevel > summary.MaxRiskLevel)
            {
                summary.MaxRiskLevel = single.MaxRiskLevel;
            }

            foreach (var f in single.Findings)
            {
                if (!summary.Findings.Contains(f))
                {
                    summary.Findings.Add(f);
                }
            }
            summary.ValidationErrors.AddRange(single.ValidationErrors);
        }

        return summary;
    }

    public PackageSecuritySummary AnalyzeRuleSecurity(AutomationRule rule)
    {
        var summary = new PackageSecuritySummary { TotalRuleCount = 1 };
        var ruleCheck = ValidateRule(rule);
        if (!ruleCheck.IsValid && !string.IsNullOrWhiteSpace(ruleCheck.ErrorMessage))
        {
            summary.ValidationErrors.Add($"{rule.Name}: {ruleCheck.ErrorMessage}");
        }

        void InspectAction(ActionConfig action)
        {
            summary.TotalActionCount++;
            var check = ValidateActionDefinition(action, allowCustomCommands: true, rule.Id);
            if (!check.IsValid && !string.IsNullOrWhiteSpace(check.ErrorMessage))
            {
                summary.ValidationErrors.Add($"{rule.Name} ({action.Type}): {check.ErrorMessage}");
            }

            if (check.RiskLevel > summary.MaxRiskLevel)
            {
                summary.MaxRiskLevel = check.RiskLevel;
            }

            switch (action.Type)
            {
                case ActionType.CustomCommand:
                    summary.CustomCommandCount++;
                    summary.Findings.Add(LocalizationManager.Format("Pkg_Find_CustomCmd", rule.Name, action.CommandText));
                    break;
                case ActionType.OpenUrl:
                    summary.OpenUrlCount++;
                    summary.Findings.Add(LocalizationManager.Format("Pkg_Find_OpenUrl", rule.Name, action.Url));
                    break;
                case ActionType.CloseApplication:
                case ActionType.CloseWindowByTitle:
                    summary.CloseAppOrWindowCount++;
                    summary.Findings.Add(LocalizationManager.Format("Pkg_Find_CloseTarget", rule.Name, action.Summary));
                    break;
                case ActionType.MoveFile:
                case ActionType.CopyFile:
                case ActionType.RenameFile:
                case ActionType.OrganizeFolderByRules:
                case ActionType.CleanTempFiles:
                case ActionType.WriteNoteToFile:
                case ActionType.WriteDailyJournalTemplate:
                    summary.FileOperationCount++;
                    if (action.Type == ActionType.CleanTempFiles)
                    {
                        summary.Findings.Add(LocalizationManager.Format("Pkg_Find_CleanTemp", rule.Name));
                    }
                    break;
                case ActionType.ManageVpnConnection:
                case ActionType.BlockSiteTemporarily:
                    summary.NetworkChangeCount++;
                    summary.Findings.Add(LocalizationManager.Format("Pkg_Find_Network", rule.Name, action.Summary));
                    break;
                case ActionType.SuspendSystem:
                case ActionType.LockWorkstation:
                    summary.SystemPowerCount++;
                    summary.Findings.Add(LocalizationManager.Format("Pkg_Find_SystemPower", rule.Name, action.Summary));
                    break;
                case ActionType.SendWebhook:
                case ActionType.SendEmailSummary:
                    summary.CommunicationCount++;
                    summary.Findings.Add(LocalizationManager.Format("Pkg_Find_Comms", rule.Name, action.Summary));
                    break;
                case ActionType.PluginAction:
                    summary.PluginActionCount++;
                    summary.Findings.Add(LocalizationManager.Format("Pkg_Find_Plugin", rule.Name, action.PluginId, action.PluginComponentId));
                    break;
            }
        }

        void InspectSteps(IEnumerable<FlowStep> steps)
        {
            foreach (var step in steps)
            {
                if (step.StepType == FlowStepType.Action && step.Action is not null)
                {
                    InspectAction(step.Action);
                }
                if (step.FallbackAction is not null)
                {
                    InspectAction(step.FallbackAction);
                }
                InspectSteps(step.ThenSteps);
                InspectSteps(step.ElseSteps);
                foreach (var b in step.ParallelBranches)
                {
                    InspectSteps(b);
                }
            }
        }

        if (rule.FlowSteps.Count > 0)
        {
            InspectSteps(rule.FlowSteps);
        }
        else
        {
            foreach (var a in rule.Actions)
            {
                InspectAction(a);
            }
        }

        foreach (var fin in rule.FinallyActions)
        {
            InspectAction(fin);
        }

        return summary;
    }

    public SecurityValidationResult ValidatePluginManifest(PluginManifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.PluginId) ||
            !Regex.IsMatch(manifest.PluginId.Trim(), @"^[a-zA-Z0-9._-]{3,64}$"))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Plug_Err_InvalidId"));
        }

        if (string.IsNullOrWhiteSpace(manifest.Name) || ContainsInvalidControlChars(manifest.Name))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Plug_Err_InvalidName"));
        }

        var perms = manifest.RequiredPermissions.ToHashSet();
        var risk = ConfirmationRiskLevel.Normal;

        foreach (var act in manifest.Actions)
        {
            if (string.IsNullOrWhiteSpace(act.ComponentId) || ContainsInvalidControlChars(act.ComponentId))
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Plug_Err_InvalidComponent"));
            }

            var kind = (act.ExecutionKind ?? string.Empty).Trim();
            switch (kind.ToLowerInvariant())
            {
                case "notification":
                    break;
                case "openurl":
                case "webhook":
                    if (!perms.Contains(PluginPermission.NetworkHttp))
                    {
                        return new SecurityValidationResult(false, LocalizationManager.Format("Plug_Err_MissingPerm", act.ComponentId, nameof(PluginPermission.NetworkHttp)));
                    }
                    if (!string.IsNullOrWhiteSpace(act.TemplateTarget) && !act.TemplateTarget.Contains('{'))
                    {
                        var urlCheck = ValidateUrl(act.TemplateTarget);
                        if (!urlCheck.IsValid) return urlCheck;
                    }
                    if (risk < ConfirmationRiskLevel.Elevated) risk = ConfirmationRiskLevel.Elevated;
                    break;
                case "writenote":
                    if (!perms.Contains(PluginPermission.ModifyFiles))
                    {
                        return new SecurityValidationResult(false, LocalizationManager.Format("Plug_Err_MissingPerm", act.ComponentId, nameof(PluginPermission.ModifyFiles)));
                    }
                    break;
                case "setvariable":
                    if (!perms.Contains(PluginPermission.ReadVariables))
                    {
                        return new SecurityValidationResult(false, LocalizationManager.Format("Plug_Err_MissingPerm", act.ComponentId, nameof(PluginPermission.ReadVariables)));
                    }
                    break;
                case "process":
                    if (!perms.Contains(PluginPermission.RunExternalProcess))
                    {
                        return new SecurityValidationResult(false, LocalizationManager.Format("Plug_Err_MissingPerm", act.ComponentId, nameof(PluginPermission.RunExternalProcess)));
                    }
                    var exeCheck = ValidateExecutablePath(act.TemplateTarget);
                    if (!exeCheck.IsValid) return exeCheck;
                    if (!string.IsNullOrWhiteSpace(act.TemplateArguments))
                    {
                        foreach (var pattern in BlockedCommandPatterns)
                        {
                            if (pattern.IsMatch($"{act.TemplateTarget} {act.TemplateArguments}"))
                            {
                                return new SecurityValidationResult(false, LocalizationManager.Get("Sec_CmdBlocked"), ConfirmationRiskLevel.Destructive);
                            }
                        }
                    }
                    risk = ConfirmationRiskLevel.Destructive;
                    break;
                default:
                    return new SecurityValidationResult(false, LocalizationManager.Format("Plug_Err_UnsupportedKind", act.ExecutionKind ?? string.Empty));
            }
        }

        foreach (var cond in manifest.Conditions)
        {
            if (string.IsNullOrWhiteSpace(cond.ComponentId) || ContainsInvalidControlChars(cond.ComponentId))
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Plug_Err_InvalidComponent"));
            }
        }

        foreach (var trig in manifest.Triggers)
        {
            if (string.IsNullOrWhiteSpace(trig.ComponentId) || ContainsInvalidControlChars(trig.ComponentId))
            {
                return new SecurityValidationResult(false, LocalizationManager.Get("Plug_Err_InvalidComponent"));
            }
        }

        return new SecurityValidationResult(true, null, risk);
    }

    public SecurityValidationResult ValidateExternalAiEndpointUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || ContainsInvalidControlChars(rawUrl))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_UrlEmpty"));
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_UrlScheme"));
        }

        bool isLocalLoopback = string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(uri.Host, "::1", StringComparison.Ordinal);

        if (uri.Scheme == Uri.UriSchemeHttp && !isLocalLoopback)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Ai_Err_HttpsRequired"));
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !isLocalLoopback)
        {
            return new SecurityValidationResult(false, LocalizationManager.Get("Sec_UrlScheme"));
        }

        if (!isLocalLoopback && System.Net.IPAddress.TryParse(uri.Host, out var ip))
        {
            var bytes = ip.GetAddressBytes();
            if (bytes.Length == 4)
            {
                if (bytes[0] == 10 ||
                    (bytes[0] == 169 && bytes[1] == 254) ||
                    (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) ||
                    (bytes[0] == 192 && bytes[1] == 168) ||
                    bytes[0] == 0)
                {
                    return new SecurityValidationResult(false, LocalizationManager.Get("Ai_Err_BlockedIp"));
                }
            }
        }

        return new SecurityValidationResult(true);
    }
}
