using System.Text;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class RuleNarrativeReport
{
    public string RuleTitle { get; init; } = string.Empty;
    public string TriggerSentence { get; init; } = string.Empty;
    public string ConditionsSentence { get; init; } = string.Empty;
    public IReadOnlyList<string> StepSentences { get; init; } = Array.Empty<string>();
    public string FinallySentence { get; init; } = string.Empty;
    public string SafeguardsSentence { get; init; } = string.Empty;
    public string FullPlainText { get; init; } = string.Empty;
}

public sealed class RuleLiveValidationSummary
{
    public bool IsValid { get; init; }
    public ConfirmationRiskLevel HighestRiskLevel { get; init; }
    public bool HasCycleRisk { get; init; }
    public bool HasErrors { get; init; }
    public bool HasWarnings { get; init; }
    public string StatusSummary { get; init; } = string.Empty;
    public IReadOnlyList<RuleDiagnosticIssue> Issues { get; init; } = Array.Empty<RuleDiagnosticIssue>();
}

/// <summary>
/// Generates a real-time plain-language explanation ("what this rule will do") and a live validation +
/// security summary for the two-panel Rule Editor and template previews across all 4 supported languages.
/// </summary>
public static class RuleNarrativeBuilder
{
    public static RuleNarrativeReport BuildNarrative(AutomationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var title = string.IsNullOrWhiteSpace(rule.Name)
            ? LocalizationManager.Get("Narr_UntitledRule")
            : rule.Name.Trim();

        var triggerText = DescribeTrigger(rule.Trigger);
        var conditionsText = DescribeConditionBlock(rule.Conditions, rule.ConditionMatchMode);

        var stepLines = new List<string>();
        if (rule.FlowSteps.Count > 0)
        {
            AppendFlowStepSentences(rule.FlowSteps, stepLines, indentLevel: 0);
        }
        else if (rule.Actions.Count > 0)
        {
            int idx = 1;
            foreach (var action in rule.Actions.OrderBy(a => a.Order))
            {
                stepLines.Add($"{idx++}. {DescribeAction(action)}");
            }
        }
        else
        {
            stepLines.Add(LocalizationManager.Get("Narr_NoActionsYet"));
        }

        var finallyText = rule.FinallyActions.Count == 0
            ? string.Empty
            : string.Join("; ", rule.FinallyActions.OrderBy(a => a.Order).Select(DescribeAction));

        var safeguardParts = new List<string>
        {
            rule.IsEnabled
                ? LocalizationManager.Get("Narr_StateActive")
                : LocalizationManager.Get("Narr_StatePaused")
        };

        if (rule.CooldownSeconds > 0)
        {
            safeguardParts.Add(LocalizationManager.Format("Narr_CooldownFormat", rule.CooldownSeconds));
        }

        if (rule.Priority != 50)
        {
            safeguardParts.Add(LocalizationManager.Format("Narr_PriorityFormat", rule.Priority));
        }

        if (rule.IgnoreQuietHours)
        {
            safeguardParts.Add(LocalizationManager.Get("Narr_IgnoresQuietHours"));
        }

        if (rule.BypassGlobalRateLimit)
        {
            safeguardParts.Add(LocalizationManager.Get("Narr_BypassesRateLimit"));
        }

        if (rule.StopOnActionError)
        {
            safeguardParts.Add(LocalizationManager.Get("Narr_StopsOnError"));
        }

        var safeguardsText = string.Join(" · ", safeguardParts);

        var sb = new StringBuilder();
        sb.AppendLine($"{LocalizationManager.Get("Narr_LabelWhen")} {triggerText}");
        sb.AppendLine($"{LocalizationManager.Get("Narr_LabelIf")} {conditionsText}");
        sb.AppendLine(LocalizationManager.Get("Narr_LabelThen"));
        foreach (var line in stepLines)
        {
            sb.AppendLine($"  {line}");
        }
        if (!string.IsNullOrWhiteSpace(finallyText))
        {
            sb.AppendLine($"{LocalizationManager.Get("Narr_LabelFinally")} {finallyText}");
        }
        sb.Append($"{LocalizationManager.Get("Narr_LabelLimits")} {safeguardsText}");

        return new RuleNarrativeReport
        {
            RuleTitle = title,
            TriggerSentence = triggerText,
            ConditionsSentence = conditionsText,
            StepSentences = stepLines,
            FinallySentence = finallyText,
            SafeguardsSentence = safeguardsText,
            FullPlainText = sb.ToString()
        };
    }

    public static RuleLiveValidationSummary BuildLiveValidation(
        AutomationRule candidate,
        IReadOnlyList<AutomationRule> existingRules,
        SecurityGuard securityGuard,
        RuleDiagnosticsService? diagnosticsService = null)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(securityGuard);

        diagnosticsService ??= new RuleDiagnosticsService(securityGuard);

        var issues = diagnosticsService.AnalyzeSingleRule(candidate, existingRules).ToList();

        var cycleCheck = securityGuard.ValidateRuleGraphCycles(candidate, existingRules);
        if (!cycleCheck.IsValid &&
            !string.IsNullOrWhiteSpace(cycleCheck.ErrorMessage) &&
            issues.All(i => i.Kind != RuleDiagnosticKind.CycleRisk))
        {
            issues.Insert(0, new RuleDiagnosticIssue
            {
                Kind = RuleDiagnosticKind.CycleRisk,
                Severity = RuleDiagnosticSeverity.Critical,
                PrimaryRuleId = candidate.Id,
                PrimaryRuleName = candidate.Name,
                Title = LocalizationManager.Get("Diag_CycleTitle"),
                Description = cycleCheck.ErrorMessage,
                Suggestion = LocalizationManager.Get("Diag_Sug_BreakCycle")
            });
        }

        var securityAnalysis = securityGuard.AnalyzeRuleSecurity(candidate);
        bool hasErrors = issues.Any(i => i.Severity >= RuleDiagnosticSeverity.Error);
        bool hasWarnings = issues.Any(i => i.Severity == RuleDiagnosticSeverity.Warning);
        bool hasCycles = issues.Any(i => i.Kind == RuleDiagnosticKind.CycleRisk);
        bool isValid = !hasErrors && !hasCycles && securityGuard.ValidateRule(candidate).IsValid;

        string status;
        if (!isValid)
        {
            status = LocalizationManager.Format("Narr_ValErrorsFormat", issues.Count(i => i.Severity >= RuleDiagnosticSeverity.Error));
        }
        else if (hasWarnings)
        {
            status = LocalizationManager.Format("Narr_ValWarningsFormat", issues.Count(i => i.Severity == RuleDiagnosticSeverity.Warning));
        }
        else if (securityAnalysis.MaxRiskLevel != ConfirmationRiskLevel.Normal)
        {
            status = LocalizationManager.Format(
                "Narr_ValElevatedFormat",
                LocalizationManager.GetEnumLabel(securityAnalysis.MaxRiskLevel));
        }
        else
        {
            status = LocalizationManager.Get("Narr_ValReadyOk");
        }

        return new RuleLiveValidationSummary
        {
            IsValid = isValid,
            HighestRiskLevel = securityAnalysis.MaxRiskLevel,
            HasCycleRisk = hasCycles,
            HasErrors = hasErrors,
            HasWarnings = hasWarnings,
            StatusSummary = status,
            Issues = issues
        };
    }

    private static string DescribeTrigger(TriggerConfig trigger)
    {
        var proc = string.IsNullOrWhiteSpace(trigger.TargetProcessName) ? "*" : trigger.TargetProcessName.Trim();
        var titleSuffix = string.IsNullOrWhiteSpace(trigger.TargetWindowTitle)
            ? string.Empty
            : $" ({LocalizationManager.GetEnumLabel(trigger.TitleMatchMode)}: \"{trigger.TargetWindowTitle.Trim()}\")";

        return trigger.Type switch
        {
            TriggerType.Schedule => LocalizationManager.Format(
                "Narr_TrigSchedule",
                trigger.ScheduleTime.ToString(@"hh\:mm"),
                LocalizationManager.GetEnumLabel(trigger.Recurrence)),
            TriggerType.ApplicationStarted => LocalizationManager.Format("Narr_TrigAppStarted", proc),
            TriggerType.ApplicationClosed => LocalizationManager.Format("Narr_TrigAppClosed", proc),
            TriggerType.ApplicationFocused => LocalizationManager.Format("Narr_TrigAppFocused", proc + titleSuffix),
            TriggerType.TabFocused => LocalizationManager.Format("Narr_TrigTabFocused", proc + titleSuffix),
            TriggerType.WindowTitleChanged => LocalizationManager.Format("Narr_TrigTitleChanged", proc + titleSuffix),
            TriggerType.WindowTitleClosed => trigger.Summary,
            TriggerType.ContinuousActivityReached => LocalizationManager.Format("Narr_TrigProcessTime", proc, trigger.ThresholdMinutes),
            TriggerType.DailyActiveReached => LocalizationManager.Format("Narr_TrigDailyActive", trigger.ThresholdMinutes),
            TriggerType.PeriodicInterval => LocalizationManager.Format("Narr_TrigPeriodic", trigger.IntervalMinutes),
            TriggerType.IdleTimeReached => LocalizationManager.Format("Narr_TrigIdle", trigger.ThresholdMinutes),
            TriggerType.ActivityResumed => LocalizationManager.Format("Narr_TrigResume", trigger.MinimumIdleMinutesForResume),
            TriggerType.SystemStartup => LocalizationManager.Get("Sum_Trig_SystemStartup"),
            TriggerType.WifiChanged => LocalizationManager.Format(
                "Narr_TrigWifi",
                LocalizationManager.GetEnumLabel(trigger.WifiMode),
                string.IsNullOrWhiteSpace(trigger.TargetWifiSsid) ? "*" : trigger.TargetWifiSsid),
            TriggerType.BatteryLowOrPowerChanged => trigger.RequirePluggedIn
                ? LocalizationManager.Get("Narr_TrigPowerPlugged")
                : LocalizationManager.Format("Narr_TrigBatteryLow", trigger.BatteryPercentThreshold),
            TriggerType.ExternalMonitorChanged => LocalizationManager.Format(
                "Narr_TrigMonitor",
                trigger.RequireExternalMonitorConnected ? LocalizationManager.Get("Narr_Connected") : LocalizationManager.Get("Narr_Disconnected")),
            TriggerType.AudioDeviceChanged => LocalizationManager.Format("Narr_TrigAudio", LocalizationManager.GetEnumLabel(trigger.AudioMode)),
            TriggerType.SessionLockChanged => LocalizationManager.Format(
                "Narr_TrigSessionLock",
                trigger.SessionLocked ? LocalizationManager.Get("Narr_Locked") : LocalizationManager.Get("Narr_Unlocked")),
            TriggerType.UsbDriveInserted => LocalizationManager.Get("Narr_TrigUsb"),
            TriggerType.ClipboardChanged => LocalizationManager.Get("Narr_TrigClipboard"),
            TriggerType.WatchedFolderFileCreated => LocalizationManager.Format(
                "Narr_TrigFolderWatch",
                string.IsNullOrWhiteSpace(trigger.WatchedFolderPath) ? "?" : trigger.WatchedFolderPath,
                trigger.WatchedFileExtension),
            TriggerType.CameraOrMicActiveChanged => LocalizationManager.Format(
                "Narr_TrigMedia",
                LocalizationManager.GetEnumLabel(trigger.MediaKind),
                trigger.MediaExpectActive ? LocalizationManager.Get("Narr_Active") : LocalizationManager.Get("Narr_Inactive")),
            TriggerType.ContextProfileChanged => LocalizationManager.Format(
                "Narr_TrigProfile",
                string.IsNullOrWhiteSpace(trigger.TargetContextProfileName) ? "*" : trigger.TargetContextProfileName),
            TriggerType.ManualOnly => LocalizationManager.Get("Narr_TrigManual"),
            TriggerType.PluginEvent => LocalizationManager.Format("Narr_TrigPlugin", $"{trigger.PluginId}/{trigger.PluginComponentId}"),
            _ => trigger.Summary
        };
    }

    private static string DescribeConditionBlock(IReadOnlyList<ConditionConfig> conditions, ConditionMatchMode mode)
    {
        if (conditions.Count == 0)
        {
            return LocalizationManager.Get("Narr_AlwaysNoConditions");
        }

        var parts = conditions.Select(DescribeCondition).ToList();
        var joiner = mode == ConditionMatchMode.Any
            ? $" {LocalizationManager.Get("Narr_JoinOr")} "
            : $" {LocalizationManager.Get("Narr_JoinAnd")} ";

        return string.Join(joiner, parts);
    }

    private static string DescribeCondition(ConditionConfig cond)
    {
        var body = cond.Summary;
        return cond.Negate
            ? LocalizationManager.Format("Narr_CondNegateFormat", body)
            : body;
    }

    private static string DescribeAction(ActionConfig action)
    {
        var baseDesc = action.Type switch
        {
            ActionType.OpenApplication => LocalizationManager.Format("Narr_ActOpenApp", action.ExecutablePathOrProcess),
            ActionType.CloseApplication => LocalizationManager.Format("Narr_ActCloseApp", action.ExecutablePathOrProcess),
            ActionType.FocusWindow => LocalizationManager.Format("Narr_ActFocusWindow", string.IsNullOrWhiteSpace(action.TargetWindowTitle) ? action.ExecutablePathOrProcess : action.TargetWindowTitle),
            ActionType.CloseWindowByTitle => LocalizationManager.Format("Narr_ActCloseTab", string.IsNullOrWhiteSpace(action.TargetWindowTitle) ? action.ExecutablePathOrProcess : action.TargetWindowTitle),
            ActionType.OpenFolder => LocalizationManager.Format("Narr_ActOpenFolder", action.FolderPath),
            ActionType.OpenUrl => LocalizationManager.Format("Narr_ActOpenUrl", action.Url),
            ActionType.ShowNotification => LocalizationManager.Format("Narr_ActNotify", action.NotificationTitle, action.NotificationMessage),
            ActionType.WaitDelay => LocalizationManager.Format("Narr_ActWaitDelay", action.DelaySeconds),
            ActionType.CopyToClipboard => LocalizationManager.Format("Narr_ActClipboard", Truncate(action.ClipboardText, 40)),
            ActionType.WriteNoteToFile => LocalizationManager.Format("Narr_ActWriteNote", action.NoteFileName),
            ActionType.CustomCommand => LocalizationManager.Format("Narr_ActCustomCmd", Truncate(action.CommandText, 40)),
            ActionType.PlaySystemSound => LocalizationManager.Get("Narr_ActPlaySound"),
            ActionType.TriggerRule => LocalizationManager.Format("Narr_ActChainRule", action.TargetRuleId?.ToString() ?? "?"),
            ActionType.SetVariable or ActionType.IncrementCounter => LocalizationManager.Format("Narr_ActVariable", action.VariableKey, LocalizationManager.GetEnumLabel(action.VariableOperation), action.VariableValue),
            ActionType.ResetDailyState => LocalizationManager.Get("Narr_ActResetDaily"),
            ActionType.SetSystemVolume => LocalizationManager.Format("Narr_ActVolume", action.VolumeMute ? LocalizationManager.Get("Narr_Muted") : $"{action.VolumePercent}%"),
            ActionType.SetScreenBrightness => LocalizationManager.Format("Narr_ActBrightness", action.BrightnessPercent),
            ActionType.SetPowerPlan => LocalizationManager.Format("Narr_ActPowerPlan", LocalizationManager.GetEnumLabel(action.PowerPlan)),
            ActionType.SetFocusAssistMode => LocalizationManager.Format("Narr_ActFocusAssist", action.FocusAssistEnable ? LocalizationManager.Get("Narr_On") : LocalizationManager.Get("Narr_Off")),
            ActionType.SwitchVirtualDesktop => LocalizationManager.Format("Narr_ActVirtualDesktop", LocalizationManager.GetEnumLabel(action.DesktopDirection)),
            ActionType.MinimizeWindow => LocalizationManager.Get("Narr_ActMinimize"),
            ActionType.MaximizeWindow => LocalizationManager.Get("Narr_ActMaximize"),
            ActionType.MoveWindowToMonitor => LocalizationManager.Format("Narr_ActMoveMonitor", action.TargetMonitorIndex),
            ActionType.ResizeWindowByProfile => LocalizationManager.Format("Narr_ActWindowLayout", LocalizationManager.GetEnumLabel(action.WindowLayout)),
            ActionType.MoveFile => LocalizationManager.Format("Narr_ActMoveFile", action.SourceFilePath, action.DestinationPath),
            ActionType.CopyFile => LocalizationManager.Format("Narr_ActCopyFile", action.SourceFilePath, action.DestinationPath),
            ActionType.RenameFile => LocalizationManager.Format("Narr_ActRenameFile", action.SourceFilePath, action.RenamePattern),
            ActionType.CreateDailyFolder => LocalizationManager.Format("Narr_ActDailyFolder", action.FolderPath),
            ActionType.CleanTempFiles => LocalizationManager.Format("Narr_ActCleanTemp", action.CleanMaxAgeHours),
            ActionType.OrganizeFolderByRules => LocalizationManager.Format("Narr_ActOrganizeFolder", action.FolderPath),
            ActionType.ManageVpnConnection => LocalizationManager.Format("Narr_ActVpn", action.VpnName, action.VpnDisconnect ? LocalizationManager.Get("Narr_Disconnect") : LocalizationManager.Get("Narr_Connect")),
            ActionType.BlockSiteTemporarily => LocalizationManager.Format("Narr_ActSiteBlock", action.BlockedDomains),
            ActionType.SendWebhook => LocalizationManager.Format("Narr_ActWebhook", action.WebhookUrl),
            ActionType.SendEmailSummary => LocalizationManager.Format("Narr_ActEmail", action.EmailRecipient),
            ActionType.WriteCalendarEvent => LocalizationManager.Format("Narr_ActCalendar", action.CalendarEventTitle),
            ActionType.WriteDailyJournalTemplate => LocalizationManager.Format("Narr_ActJournal", action.NoteFileName),
            ActionType.CopyDailyStatsToClipboard => LocalizationManager.Get("Narr_ActCopyStats"),
            ActionType.SwitchContextProfile => LocalizationManager.Format("Narr_ActSwitchProfile", action.TargetContextProfileName),
            ActionType.PluginAction => LocalizationManager.Format("Narr_ActPlugin", $"{action.PluginId}/{action.PluginComponentId}"),
            _ => action.Summary
        };

        if (action.Type == ActionType.CustomCommand ||
            action.Type == ActionType.BlockSiteTemporarily ||
            action.AllowForceKillOnTimeout ||
            action.RequireConfirmation)
        {
            baseDesc += $" [{LocalizationManager.Get("Narr_ConfirmRequiredTag")}]";
        }

        return baseDesc;
    }

    private static void AppendFlowStepSentences(IReadOnlyList<FlowStep> steps, List<string> output, int indentLevel)
    {
        var indent = new string(' ', indentLevel * 2);
        int idx = 1;
        foreach (var step in steps)
        {
            switch (step.StepType)
            {
                case FlowStepType.Action:
                {
                    var text = step.Action is not null ? DescribeAction(step.Action) : step.Summary;
                    if (step.RetryCount > 0)
                    {
                        text += $" ({LocalizationManager.Format("Narr_RetryTag", step.RetryCount)})";
                    }
                    if (step.FallbackAction is not null)
                    {
                        text += $" → {LocalizationManager.Format("Narr_FallbackTag", DescribeAction(step.FallbackAction))}";
                    }
                    output.Add($"{indent}{idx++}. {text}");
                    break;
                }
                case FlowStepType.IfElse:
                {
                    var condText = DescribeConditionBlock(step.Conditions, step.ConditionMatchMode);
                    output.Add($"{indent}{idx++}. {LocalizationManager.Format("Narr_FlowIf", condText)}");
                    if (step.ThenSteps.Count > 0)
                    {
                        output.Add($"{indent}  {LocalizationManager.Get("Narr_FlowThenBranch")}");
                        AppendFlowStepSentences(step.ThenSteps, output, indentLevel + 2);
                    }
                    if (step.ElseSteps.Count > 0)
                    {
                        output.Add($"{indent}  {LocalizationManager.Get("Narr_FlowElseBranch")}");
                        AppendFlowStepSentences(step.ElseSteps, output, indentLevel + 2);
                    }
                    break;
                }
                case FlowStepType.LoopUntil:
                {
                    var condText = DescribeConditionBlock(step.Conditions, step.ConditionMatchMode);
                    output.Add($"{indent}{idx++}. {LocalizationManager.Format("Narr_FlowLoop", step.MaxIterations, condText)}");
                    if (step.ThenSteps.Count > 0)
                    {
                        AppendFlowStepSentences(step.ThenSteps, output, indentLevel + 1);
                    }
                    break;
                }
                case FlowStepType.WaitForCondition:
                {
                    var condText = DescribeConditionBlock(step.Conditions, step.ConditionMatchMode);
                    output.Add($"{indent}{idx++}. {LocalizationManager.Format("Narr_FlowWaitCond", step.WaitTimeoutSeconds, condText)}");
                    break;
                }
                case FlowStepType.Parallel:
                {
                    output.Add($"{indent}{idx++}. {LocalizationManager.Format("Narr_FlowParallel", step.ParallelBranches.Count)}");
                    for (int b = 0; b < step.ParallelBranches.Count; b++)
                    {
                        output.Add($"{indent}  {LocalizationManager.Format("Narr_FlowBranchNum", b + 1)}");
                        AppendFlowStepSentences(step.ParallelBranches[b], output, indentLevel + 2);
                    }
                    break;
                }
            }
        }
    }

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value)) return "-";
        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen] + "…";
    }
}
