using System.Text.RegularExpressions;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class RuleDiagnosticsService : IRuleDiagnosticsService
{
    private readonly SecurityGuard _securityGuard;

    public RuleDiagnosticsService(SecurityGuard securityGuard)
    {
        _securityGuard = securityGuard;
    }

    public IReadOnlyList<RuleDiagnosticIssue> AnalyzeSingleRule(
        AutomationRule candidate,
        IReadOnlyList<AutomationRule> existingRules)
    {
        var merged = new List<AutomationRule>(existingRules.Count + 1);
        foreach (var r in existingRules)
        {
            if (r.Id != candidate.Id)
            {
                merged.Add(r);
            }
        }
        merged.Add(candidate);

        var all = AnalyzeRuleSet(merged);
        return all
            .Where(i => i.PrimaryRuleId == candidate.Id || i.SecondaryRuleId == candidate.Id)
            .OrderByDescending(i => i.Severity)
            .ToList();
    }

    public IReadOnlyList<RuleDiagnosticIssue> AnalyzeRuleSet(IReadOnlyList<AutomationRule> rules)
    {
        var issues = new List<RuleDiagnosticIssue>();
        var byId = rules.GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.First());

        // 1. Per-rule structural, condition, regex, target, loop, and security checks
        foreach (var rule in rules)
        {
            var sec = _securityGuard.ValidateRule(rule);
            if (!sec.IsValid && !string.IsNullOrWhiteSpace(sec.ErrorMessage))
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.SecurityWarning,
                    Severity = RuleDiagnosticSeverity.Error,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_ValidationError"),
                    Description = sec.ErrorMessage,
                    Suggestion = LocalizationManager.Get("Diag_Sug_FixValidation")
                });
            }

            if (rule.Trigger.TitleMatchMode == TitleMatchMode.Regex &&
                !string.IsNullOrWhiteSpace(rule.Trigger.TargetWindowTitle) &&
                !IsValidRegex(rule.Trigger.TargetWindowTitle))
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.MissingTarget,
                    Severity = RuleDiagnosticSeverity.Error,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_InvalidRegex"),
                    Description = rule.Trigger.TargetWindowTitle,
                    Suggestion = LocalizationManager.Get("Diag_Sug_FixRegex")
                });
            }

            AnalyzeConditions(rule, rule.Conditions, rule.ConditionMatchMode, issues);
            AnalyzeFlowSteps(rule, rule.FlowSteps, byId, issues);

            foreach (var action in rule.Actions.Concat(rule.FinallyActions))
            {
                CheckActionTargets(rule, action, byId, issues);
            }
        }

        // 2. Multi-rule cycles via TriggerRule
        DetectTriggerRuleCycles(rules, issues);

        // 3. Pairwise trigger & action conflicts / duplicates across enabled rules
        var enabled = rules.Where(r => r.IsEnabled).ToList();
        for (int i = 0; i < enabled.Count; i++)
        {
            for (int j = i + 1; j < enabled.Count; j++)
            {
                var a = enabled[i];
                var b = enabled[j];
                if (!TriggersOverlap(a.Trigger, b.Trigger))
                {
                    continue;
                }

                bool condCompatible = ConditionsCanCoexist(a.Conditions, a.ConditionMatchMode, b.Conditions, b.ConditionMatchMode);
                if (!condCompatible)
                {
                    continue;
                }

                var actionsA = CollectEffectiveActions(a).ToList();
                var actionsB = CollectEffectiveActions(b).ToList();

                bool foundActionConflict = false;
                foreach (var actA in actionsA)
                {
                    foreach (var actB in actionsB)
                    {
                        if (AreConflictingActions(actA, actB, out var conflictDetail))
                        {
                            foundActionConflict = true;
                            issues.Add(new RuleDiagnosticIssue
                            {
                                Kind = RuleDiagnosticKind.Conflict,
                                Severity = RuleDiagnosticSeverity.Warning,
                                PrimaryRuleId = a.Id,
                                PrimaryRuleName = a.Name,
                                SecondaryRuleId = b.Id,
                                SecondaryRuleName = b.Name,
                                Title = LocalizationManager.Format("Diag_ConflictTitle", a.Name, b.Name),
                                Description = conflictDetail,
                                Suggestion = LocalizationManager.Get("Diag_Sug_ResolveConflict")
                            });
                        }
                    }
                }

                if (!foundActionConflict &&
                    a.Trigger.Type != TriggerType.ManualOnly &&
                    HasIdenticalPrimaryAction(actionsA, actionsB))
                {
                    issues.Add(new RuleDiagnosticIssue
                    {
                        Kind = RuleDiagnosticKind.DuplicateTrigger,
                        Severity = RuleDiagnosticSeverity.Info,
                        PrimaryRuleId = a.Id,
                        PrimaryRuleName = a.Name,
                        SecondaryRuleId = b.Id,
                        SecondaryRuleName = b.Name,
                        Title = LocalizationManager.Format("Diag_DuplicateTitle", a.Name, b.Name),
                        Description = LocalizationManager.Get("Diag_DuplicateDesc"),
                        Suggestion = LocalizationManager.Get("Diag_Sug_MergeOrDisable")
                    });
                }
            }
        }

        return issues
            .OrderByDescending(i => i.Severity)
            .ThenBy(i => i.PrimaryRuleName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void AnalyzeConditions(
        AutomationRule rule,
        IReadOnlyList<ConditionConfig> conditions,
        ConditionMatchMode mode,
        List<RuleDiagnosticIssue> issues)
    {
        foreach (var cond in conditions)
        {
            if (cond.Type == ConditionType.DaysOfWeek && cond.DaysOfWeek.Count == 0)
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.ImpossibleCondition,
                    Severity = RuleDiagnosticSeverity.Error,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_EmptyDays"),
                    Description = cond.Summary,
                    Suggestion = LocalizationManager.Get("Diag_Sug_SelectDay")
                });
            }

            if (cond.Type == ConditionType.TimeRange && cond.StartTime == cond.EndTime)
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.ImpossibleCondition,
                    Severity = RuleDiagnosticSeverity.Warning,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_ZeroTimeRange"),
                    Description = cond.Summary,
                    Suggestion = LocalizationManager.Get("Diag_Sug_TimeRange")
                });
            }

            if (cond.TitleMatchMode == TitleMatchMode.Regex &&
                !string.IsNullOrWhiteSpace(cond.TargetWindowTitle) &&
                !IsValidRegex(cond.TargetWindowTitle))
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.MissingTarget,
                    Severity = RuleDiagnosticSeverity.Error,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_InvalidRegex"),
                    Description = cond.TargetWindowTitle,
                    Suggestion = LocalizationManager.Get("Diag_Sug_FixRegex")
                });
            }
        }

        if (mode != ConditionMatchMode.All || conditions.Count < 2)
        {
            return;
        }

        // Idle vs Not Idle under AND
        bool hasIdleTrue = conditions.Any(c => c.Type == ConditionType.IdleState && ((c.ExpectedIsIdle && !c.Negate) || (!c.ExpectedIsIdle && c.Negate)));
        bool hasIdleFalse = conditions.Any(c => c.Type == ConditionType.IdleState && ((!c.ExpectedIsIdle && !c.Negate) || (c.ExpectedIsIdle && c.Negate)));
        if (hasIdleTrue && hasIdleFalse)
        {
            issues.Add(new RuleDiagnosticIssue
            {
                Kind = RuleDiagnosticKind.ImpossibleCondition,
                Severity = RuleDiagnosticSeverity.Error,
                PrimaryRuleId = rule.Id,
                PrimaryRuleName = rule.Name,
                Title = LocalizationManager.Get("Diag_ContradictoryIdle"),
                Description = LocalizationManager.Get("Diag_ContradictoryIdleDesc"),
                Suggestion = LocalizationManager.Get("Diag_Sug_UseOrMode")
            });
        }

        // Disjoint DaysOfWeek under AND
        var daySets = conditions.Where(c => c.Type == ConditionType.DaysOfWeek && !c.Negate && c.DaysOfWeek.Count > 0)
            .Select(c => c.DaysOfWeek.ToHashSet())
            .ToList();
        if (daySets.Count >= 2)
        {
            var intersection = new HashSet<DayOfWeek>(daySets[0]);
            for (int i = 1; i < daySets.Count; i++)
            {
                intersection.IntersectWith(daySets[i]);
            }
            if (intersection.Count == 0)
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.ImpossibleCondition,
                    Severity = RuleDiagnosticSeverity.Error,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_DisjointDays"),
                    Description = LocalizationManager.Get("Diag_DisjointDaysDesc"),
                    Suggestion = LocalizationManager.Get("Diag_Sug_UseOrMode")
                });
            }
        }

        // DailyActiveMinutes contradictory min/max bounds (>= X AND <= Y where X > Y)
        var minBounds = conditions.Where(c => c.Type == ConditionType.DailyActiveMinutes && !c.Negate && c.ExpectedMatchAtLeast).Select(c => c.MinimumMinutes).ToList();
        var maxBounds = conditions.Where(c => c.Type == ConditionType.DailyActiveMinutes && !c.Negate && !c.ExpectedMatchAtLeast).Select(c => c.MinimumMinutes).ToList();
        if (minBounds.Count > 0 && maxBounds.Count > 0 && minBounds.Max() > maxBounds.Min())
        {
            issues.Add(new RuleDiagnosticIssue
            {
                Kind = RuleDiagnosticKind.ImpossibleCondition,
                Severity = RuleDiagnosticSeverity.Error,
                PrimaryRuleId = rule.Id,
                PrimaryRuleName = rule.Name,
                Title = LocalizationManager.Get("Diag_ImpossibleMinutes"),
                Description = $">= {minBounds.Max()}m & <= {maxBounds.Min()}m",
                Suggestion = LocalizationManager.Get("Diag_Sug_FixBounds")
            });
        }

        // Two distinct ContextProfiles required simultaneously
        var requiredProfiles = conditions
            .Where(c => c.Type == ConditionType.ContextProfileActive && !c.Negate)
            .Select(c => string.IsNullOrWhiteSpace(c.TargetContextProfileName) ? c.TargetContextProfileId?.ToString() : c.TargetContextProfileName.Trim())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (requiredProfiles.Count >= 2)
        {
            issues.Add(new RuleDiagnosticIssue
            {
                Kind = RuleDiagnosticKind.ImpossibleCondition,
                Severity = RuleDiagnosticSeverity.Error,
                PrimaryRuleId = rule.Id,
                PrimaryRuleName = rule.Name,
                Title = LocalizationManager.Get("Diag_ContradictoryProfiles"),
                Description = string.Join(" & ", requiredProfiles),
                Suggestion = LocalizationManager.Get("Diag_Sug_UseOrMode")
            });
        }

        // Battery PluggedIn vs OnBattery under AND
        bool reqPlugged = conditions.Any(c => c.Type == ConditionType.BatteryOrPowerState && !c.Negate && c.ExpectPluggedIn);
        bool reqOnBat = conditions.Any(c => c.Type == ConditionType.BatteryOrPowerState && !c.Negate && !c.ExpectPluggedIn);
        if (reqPlugged && reqOnBat)
        {
            issues.Add(new RuleDiagnosticIssue
            {
                Kind = RuleDiagnosticKind.ImpossibleCondition,
                Severity = RuleDiagnosticSeverity.Error,
                PrimaryRuleId = rule.Id,
                PrimaryRuleName = rule.Name,
                Title = LocalizationManager.Get("Diag_ContradictoryPower"),
                Description = LocalizationManager.Get("Diag_ContradictoryPowerDesc"),
                Suggestion = LocalizationManager.Get("Diag_Sug_UseOrMode")
            });
        }

        // Disjoint non-wrapping TimeRanges under AND
        var timeRanges = conditions
            .Where(c => c.Type == ConditionType.TimeRange && !c.Negate && c.StartTime < c.EndTime)
            .ToList();
        for (int i = 0; i < timeRanges.Count; i++)
        {
            for (int j = i + 1; j < timeRanges.Count; j++)
            {
                var t1 = timeRanges[i];
                var t2 = timeRanges[j];
                if (t1.EndTime < t2.StartTime || t2.EndTime < t1.StartTime)
                {
                    issues.Add(new RuleDiagnosticIssue
                    {
                        Kind = RuleDiagnosticKind.ImpossibleCondition,
                        Severity = RuleDiagnosticSeverity.Error,
                        PrimaryRuleId = rule.Id,
                        PrimaryRuleName = rule.Name,
                        Title = LocalizationManager.Get("Diag_DisjointTimeRanges"),
                        Description = $"{t1.StartTime:hh\\:mm}-{t1.EndTime:hh\\:mm} & {t2.StartTime:hh\\:mm}-{t2.EndTime:hh\\:mm}",
                        Suggestion = LocalizationManager.Get("Diag_Sug_UseOrMode")
                    });
                }
            }
        }
    }

    private static void AnalyzeFlowSteps(
        AutomationRule rule,
        IReadOnlyList<FlowStep> steps,
        IReadOnlyDictionary<Guid, AutomationRule> byId,
        List<RuleDiagnosticIssue> issues)
    {
        foreach (var step in steps)
        {
            if (step.Conditions.Count > 0)
            {
                AnalyzeConditions(rule, step.Conditions, step.ConditionMatchMode, issues);
            }

            if (step.StepType == FlowStepType.Action && step.Action is not null)
            {
                CheckActionTargets(rule, step.Action, byId, issues);
            }
            if (step.FallbackAction is not null)
            {
                CheckActionTargets(rule, step.FallbackAction, byId, issues);
            }

            if (step.StepType == FlowStepType.LoopUntil && step.Conditions.Count == 0 && step.MaxIterations >= 25)
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.LoopBoundsRisk,
                    Severity = RuleDiagnosticSeverity.Warning,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_LoopNoExitCond"),
                    Description = $"{step.Summary} ({step.MaxIterations}x)",
                    Suggestion = LocalizationManager.Get("Diag_Sug_LoopCond")
                });
            }

            AnalyzeFlowSteps(rule, step.ThenSteps, byId, issues);
            AnalyzeFlowSteps(rule, step.ElseSteps, byId, issues);
            foreach (var b in step.ParallelBranches)
            {
                AnalyzeFlowSteps(rule, b, byId, issues);
            }
        }
    }

    private static void CheckActionTargets(
        AutomationRule rule,
        ActionConfig action,
        IReadOnlyDictionary<Guid, AutomationRule> byId,
        List<RuleDiagnosticIssue> issues)
    {
        if (action.Type == ActionType.TriggerRule)
        {
            if (!action.TargetRuleId.HasValue || !byId.ContainsKey(action.TargetRuleId.Value))
            {
                issues.Add(new RuleDiagnosticIssue
                {
                    Kind = RuleDiagnosticKind.MissingTarget,
                    Severity = RuleDiagnosticSeverity.Error,
                    PrimaryRuleId = rule.Id,
                    PrimaryRuleName = rule.Name,
                    Title = LocalizationManager.Get("Diag_MissingTargetRule"),
                    Description = action.TargetRuleId?.ToString() ?? "-",
                    Suggestion = LocalizationManager.Get("Diag_Sug_FixTargetRule")
                });
            }
        }
    }

    private static void DetectTriggerRuleCycles(IReadOnlyList<AutomationRule> rules, List<RuleDiagnosticIssue> issues)
    {
        var adjacency = new Dictionary<Guid, List<Guid>>();
        var names = new Dictionary<Guid, string>();
        foreach (var r in rules)
        {
            names[r.Id] = r.Name;
            adjacency[r.Id] = CollectEffectiveActions(r)
                .Where(a => a.Type == ActionType.TriggerRule && a.TargetRuleId.HasValue)
                .Select(a => a.TargetRuleId!.Value)
                .Distinct()
                .ToList();
        }

        var state = new Dictionary<Guid, int>(); // 0 unvisited, 1 visiting, 2 visited
        var reportedCycles = new HashSet<string>(StringComparer.Ordinal);

        void Dfs(Guid current, List<Guid> path)
        {
            state[current] = 1;
            path.Add(current);

            if (adjacency.TryGetValue(current, out var nexts))
            {
                foreach (var next in nexts)
                {
                    state.TryGetValue(next, out int st);
                    if (st == 1)
                    {
                        int idx = path.IndexOf(next);
                        var cycleIds = path.Skip(idx).Append(next).ToList();
                        var sig = string.Join("->", cycleIds.OrderBy(x => x));
                        if (reportedCycles.Add(sig))
                        {
                            var chainText = string.Join(" → ", cycleIds.Select(id => names.TryGetValue(id, out var n) ? n : id.ToString()));
                            issues.Add(new RuleDiagnosticIssue
                            {
                                Kind = RuleDiagnosticKind.CycleRisk,
                                Severity = RuleDiagnosticSeverity.Critical,
                                PrimaryRuleId = current,
                                PrimaryRuleName = names.TryGetValue(current, out var cn) ? cn : current.ToString(),
                                SecondaryRuleId = next,
                                SecondaryRuleName = names.TryGetValue(next, out var nn) ? nn : next.ToString(),
                                Title = LocalizationManager.Get("Diag_CycleTitle"),
                                Description = chainText,
                                Suggestion = LocalizationManager.Get("Diag_Sug_BreakCycle")
                            });
                        }
                    }
                    else if (st == 0 && adjacency.ContainsKey(next))
                    {
                        Dfs(next, path);
                    }
                }
            }

            path.RemoveAt(path.Count - 1);
            state[current] = 2;
        }

        foreach (var r in rules)
        {
            if (!state.TryGetValue(r.Id, out int st) || st == 0)
            {
                Dfs(r.Id, new List<Guid>());
            }
        }
    }

    private static IEnumerable<ActionConfig> CollectEffectiveActions(AutomationRule rule)
    {
        if (rule.FlowSteps.Count == 0)
        {
            foreach (var a in rule.Actions) yield return a;
        }
        else
        {
            foreach (var a in CollectFromSteps(rule.FlowSteps)) yield return a;
        }
        foreach (var fin in rule.FinallyActions) yield return fin;
    }

    private static IEnumerable<ActionConfig> CollectFromSteps(IEnumerable<FlowStep> steps)
    {
        foreach (var step in steps)
        {
            if (step.StepType == FlowStepType.Action && step.Action is not null) yield return step.Action;
            if (step.FallbackAction is not null) yield return step.FallbackAction;
            foreach (var a in CollectFromSteps(step.ThenSteps)) yield return a;
            foreach (var a in CollectFromSteps(step.ElseSteps)) yield return a;
            foreach (var branch in step.ParallelBranches)
            {
                foreach (var a in CollectFromSteps(branch)) yield return a;
            }
        }
    }

    private static bool TriggersOverlap(TriggerConfig a, TriggerConfig b)
    {
        if (a.Type != b.Type)
        {
            return false;
        }

        return a.Type switch
        {
            TriggerType.Schedule => a.ScheduleTime.Hours == b.ScheduleTime.Hours && a.ScheduleTime.Minutes == b.ScheduleTime.Minutes,
            TriggerType.ApplicationStarted or TriggerType.ApplicationClosed =>
                string.Equals(SecurityGuard.NormalizeProcessName(a.TargetProcessName), SecurityGuard.NormalizeProcessName(b.TargetProcessName), StringComparison.OrdinalIgnoreCase),
            TriggerType.ApplicationFocused or TriggerType.TabFocused or TriggerType.WindowTitleChanged =>
                TextOverlap(a.TargetProcessName, b.TargetProcessName) &&
                TextOverlap(a.TargetWindowTitle, b.TargetWindowTitle) &&
                TextOverlap(a.TargetTabId, b.TargetTabId),
            TriggerType.BatteryLowOrPowerChanged => a.RequirePluggedIn == b.RequirePluggedIn,
            TriggerType.SessionLockChanged => a.SessionLocked == b.SessionLocked,
            TriggerType.CameraOrMicActiveChanged => a.MediaExpectActive == b.MediaExpectActive,
            _ => true
        };
    }

    private static bool TextOverlap(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
        {
            return true;
        }
        return a.Contains(b, StringComparison.OrdinalIgnoreCase) || b.Contains(a, StringComparison.OrdinalIgnoreCase);
    }

    private static bool ConditionsCanCoexist(
        IReadOnlyList<ConditionConfig> condsA,
        ConditionMatchMode modeA,
        IReadOnlyList<ConditionConfig> condsB,
        ConditionMatchMode modeB)
    {
        if (modeA == ConditionMatchMode.All && modeB == ConditionMatchMode.All)
        {
            var daysA = condsA.Where(c => c.Type == ConditionType.DaysOfWeek && !c.Negate && c.DaysOfWeek.Count > 0).SelectMany(c => c.DaysOfWeek).ToHashSet();
            var daysB = condsB.Where(c => c.Type == ConditionType.DaysOfWeek && !c.Negate && c.DaysOfWeek.Count > 0).SelectMany(c => c.DaysOfWeek).ToHashSet();
            if (daysA.Count > 0 && daysB.Count > 0 && !daysA.Overlaps(daysB))
            {
                return false;
            }
        }
        return true;
    }

    private static bool AreConflictingActions(ActionConfig a, ActionConfig b, out string detail)
    {
        detail = string.Empty;

        if ((a.Type == ActionType.OpenApplication && b.Type == ActionType.CloseApplication) ||
            (b.Type == ActionType.OpenApplication && a.Type == ActionType.CloseApplication))
        {
            var pA = SecurityGuard.NormalizeProcessName(a.ExecutablePathOrProcess);
            var pB = SecurityGuard.NormalizeProcessName(b.ExecutablePathOrProcess);
            if (!string.IsNullOrWhiteSpace(pA) && string.Equals(pA, pB, StringComparison.OrdinalIgnoreCase))
            {
                detail = LocalizationManager.Format("Diag_Conflict_OpenClose", pA);
                return true;
            }
        }

        if (a.Type == ActionType.SetSystemVolume && b.Type == ActionType.SetSystemVolume &&
            Math.Abs(a.VolumePercent - b.VolumePercent) >= 15)
        {
            detail = LocalizationManager.Format("Diag_Conflict_Values", nameof(ActionType.SetSystemVolume), $"{a.VolumePercent}%", $"{b.VolumePercent}%");
            return true;
        }

        if (a.Type == ActionType.SetScreenBrightness && b.Type == ActionType.SetScreenBrightness &&
            Math.Abs(a.BrightnessPercent - b.BrightnessPercent) >= 15)
        {
            detail = LocalizationManager.Format("Diag_Conflict_Values", nameof(ActionType.SetScreenBrightness), $"{a.BrightnessPercent}%", $"{b.BrightnessPercent}%");
            return true;
        }

        if (a.Type == ActionType.SetPowerPlan && b.Type == ActionType.SetPowerPlan && a.PowerPlan != b.PowerPlan)
        {
            detail = LocalizationManager.Format("Diag_Conflict_Values", nameof(ActionType.SetPowerPlan), a.PowerPlan, b.PowerPlan);
            return true;
        }

        if (a.Type == ActionType.SetFocusAssistMode && b.Type == ActionType.SetFocusAssistMode && a.FocusAssistEnable != b.FocusAssistEnable)
        {
            detail = LocalizationManager.Format("Diag_Conflict_Values", nameof(ActionType.SetFocusAssistMode), a.FocusAssistEnable, b.FocusAssistEnable);
            return true;
        }

        if (a.Type == ActionType.SwitchContextProfile && b.Type == ActionType.SwitchContextProfile &&
            !string.Equals(a.TargetContextProfileName, b.TargetContextProfileName, StringComparison.OrdinalIgnoreCase))
        {
            detail = LocalizationManager.Format("Diag_Conflict_Values", nameof(ActionType.SwitchContextProfile), a.TargetContextProfileName, b.TargetContextProfileName);
            return true;
        }

        return false;
    }

    private static bool HasIdenticalPrimaryAction(IReadOnlyList<ActionConfig> a, IReadOnlyList<ActionConfig> b)
    {
        if (a.Count == 0 || b.Count == 0) return false;
        return a[0].Type == b[0].Type && string.Equals(a[0].Summary, b[0].Summary, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsValidRegex(string pattern)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
