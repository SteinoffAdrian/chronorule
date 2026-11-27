using ChronoRule.Core.Automation;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class RuleSimulatorService : IRuleSimulatorService
{
    private readonly IActivityRepository _activityRepository;
    private readonly ConditionEvaluator _conditionEvaluator;
    private readonly IVariableService? _variableService;
    private readonly IContextProfileService? _contextProfileService;

    public RuleSimulatorService(
        IActivityRepository activityRepository,
        ConditionEvaluator conditionEvaluator,
        IVariableService? variableService = null,
        IContextProfileService? contextProfileService = null)
    {
        _activityRepository = activityRepository;
        _conditionEvaluator = conditionEvaluator;
        _variableService = variableService;
        _contextProfileService = contextProfileService;
    }

    public async Task<SimulationResult> SimulateRuleAsync(
        AutomationRule rule,
        int lookbackDays = 14,
        CancellationToken ct = default)
    {
        int safeDays = Math.Clamp(lookbackDays, 1, 90);
        var endLocal = DateTime.Now;
        var startLocal = endLocal.Date.AddDays(-(safeDays - 1));

        var sessions = await _activityRepository.QuerySessionsAsync(
            startLocal,
            endLocal,
            categoryId: null,
            processName: null,
            includeIdle: true,
            limit: 5000,
            ct: ct).ConfigureAwait(false);

        var ordered = sessions.OrderBy(s => s.StartTimeLocal).ToList();
        var result = new SimulationResult
        {
            RuleId = rule.Id,
            RuleName = rule.Name,
            LookbackDays = safeDays,
            SessionsInspected = ordered.Count
        };

        var dailySecondsByDate = ordered
            .Where(s => !s.IsIdle)
            .GroupBy(s => s.StartTimeLocal.Date)
            .ToDictionary(g => g.Key, g => g.Sum(s => s.DurationSeconds));

        var candidateEvents = BuildCandidateTimeline(rule, ordered, startLocal, endLocal, dailySecondsByDate, out bool realtimeOnly);
        result.UsesRealtimeOnlySignals = realtimeOnly;
        if (realtimeOnly)
        {
            result.Notes = LocalizationManager.Get("Sim_RealtimeSignalNote");
        }

        DateTime? lastExecutedUtc = null;
        var activeProfile = _contextProfileService?.ActiveProfile;

        foreach (var ev in candidateEvents)
        {
            ct.ThrowIfCancellationRequested();
            result.TotalTriggerMatches++;

            var utc = ev.TimestampLocal.ToUniversalTime();
            if (rule.CooldownSeconds > 0 && lastExecutedUtc.HasValue)
            {
                var elapsed = utc - lastExecutedUtc.Value;
                if (elapsed < TimeSpan.FromSeconds(rule.CooldownSeconds))
                {
                    result.SkippedByCooldownCount++;
                    result.Matches.Add(new SimulationMatchRecord
                    {
                        TimestampLocal = ev.TimestampLocal,
                        TriggerSource = ev.TriggerSource,
                        MatchedAppOrTab = ev.MatchedLabel,
                        WouldExecute = false,
                        SkipReason = LocalizationManager.Format("Sim_SkipCooldown", rule.CooldownSeconds)
                    });
                    continue;
                }
            }

            var ctx = new AutomationContext
            {
                NowLocal = ev.TimestampLocal,
                NowUtc = utc,
                TriggerSource = ev.TriggerSource,
                TriggerProcessName = ev.ProcessName,
                ForegroundWindow = ev.WindowInfo,
                TriggerWindow = ev.WindowInfo,
                RunningProcesses = ev.RunningProcesses,
                OpenWindows = ev.WindowInfo is null
                    ? Array.Empty<OpenWindowInfo>()
                    : new[]
                    {
                        new OpenWindowInfo
                        {
                            ProcessName = ev.WindowInfo.ProcessName,
                            ApplicationName = ev.WindowInfo.ApplicationName,
                            WindowTitle = ev.WindowInfo.WindowTitle,
                            TabUniqueId = ev.WindowInfo.ResolvedTabUniqueId
                        }
                    },
                IsUserIdle = ev.IsIdle,
                IdleDuration = ev.IsIdle ? TimeSpan.FromSeconds(ev.DurationSeconds) : TimeSpan.Zero,
                ContinuousActivity = ev.ContinuousActivity,
                DailyActiveDuration = ev.DailyActiveDuration,
                IsManualTest = false,
                CurrentRuleId = rule.Id,
                VariableService = _variableService,
                ActiveContextProfileId = activeProfile?.Id,
                ActiveContextProfileName = activeProfile?.Name ?? string.Empty
            };

            bool condOk = _conditionEvaluator.EvaluateAllWithTrace(rule, ctx, out var failedReason, out var trace);
            var traceStrings = trace.Select(t => $"{t.StatusSymbol} {t.Summary} ({t.Detail})").ToList();

            if (!condOk)
            {
                result.SkippedByConditionCount++;
                result.Matches.Add(new SimulationMatchRecord
                {
                    TimestampLocal = ev.TimestampLocal,
                    TriggerSource = ev.TriggerSource,
                    MatchedAppOrTab = ev.MatchedLabel,
                    WouldExecute = false,
                    SkipReason = failedReason ?? LocalizationManager.Get("Sim_SkipCondition"),
                    ConditionTrace = traceStrings
                });
                continue;
            }

            lastExecutedUtc = utc;
            result.WouldExecuteCount++;
            var simulatedActions = SimulateFlowAndActions(rule, ctx);

            result.Matches.Add(new SimulationMatchRecord
            {
                TimestampLocal = ev.TimestampLocal,
                TriggerSource = ev.TriggerSource,
                MatchedAppOrTab = ev.MatchedLabel,
                WouldExecute = true,
                SimulatedActions = simulatedActions,
                ConditionTrace = traceStrings
            });
        }

        if (result.Matches.Count > 300)
        {
            result.Matches = result.Matches.Take(300).ToList();
        }

        return result;
    }

    private List<string> SimulateFlowAndActions(AutomationRule rule, AutomationContext ctx)
    {
        var list = new List<string>();
        if (rule.FlowSteps.Count == 0)
        {
            foreach (var action in rule.Actions.OrderBy(a => a.Order))
            {
                list.Add($"[Dry-Run] {action.Type}: {PlaceholderExpander.Expand(action.Summary, ctx, rule.Name)}");
            }
        }
        else
        {
            SimulateSteps(rule, rule.FlowSteps, "Main", ctx, list);
        }

        foreach (var fin in rule.FinallyActions.OrderBy(a => a.Order))
        {
            list.Add($"[Finally] {fin.Type}: {PlaceholderExpander.Expand(fin.Summary, ctx, rule.Name)}");
        }
        return list;
    }

    private void SimulateSteps(AutomationRule rule, IReadOnlyList<FlowStep> steps, string branch, AutomationContext ctx, List<string> output)
    {
        foreach (var step in steps)
        {
            switch (step.StepType)
            {
                case FlowStepType.Action:
                    output.Add($"[{branch}] {step.Action.Type}: {PlaceholderExpander.Expand(step.Action.Summary, ctx, rule.Name)}");
                    break;
                case FlowStepType.IfElse:
                {
                    bool passed = _conditionEvaluator.EvaluateConditionsWithTrace(step.Conditions, step.ConditionMatchMode, rule, ctx, out _, out _);
                    output.Add($"[{branch}] IfElse → {(passed ? "Then" : "Else")}");
                    SimulateSteps(rule, passed ? step.ThenSteps : step.ElseSteps, $"{branch}/{(passed ? "Then" : "Else")}", ctx, output);
                    break;
                }
                case FlowStepType.LoopUntil:
                    output.Add($"[{branch}] LoopUntil (max {step.MaxIterations}x)");
                    SimulateSteps(rule, step.ThenSteps, $"{branch}/Loop", ctx, output);
                    break;
                case FlowStepType.WaitForCondition:
                    output.Add($"[{branch}] WaitForCondition ({step.WaitTimeoutSeconds}s)");
                    break;
                case FlowStepType.Parallel:
                    output.Add($"[{branch}] Parallel ({step.ParallelBranches.Count} ramas) + Join");
                    for (int i = 0; i < step.ParallelBranches.Count; i++)
                    {
                        SimulateSteps(rule, step.ParallelBranches[i], $"{branch}/P{i + 1}", ctx, output);
                    }
                    break;
            }
        }
    }

    private static List<SimulatedEvent> BuildCandidateTimeline(
        AutomationRule rule,
        List<ActivitySession> sessions,
        DateTime startLocal,
        DateTime endLocal,
        Dictionary<DateTime, long> dailySecondsByDate,
        out bool realtimeOnly)
    {
        realtimeOnly = false;
        var list = new List<SimulatedEvent>();
        var trigger = rule.Trigger;

        switch (trigger.Type)
        {
            case TriggerType.ApplicationFocused:
            case TriggerType.TabFocused:
            case TriggerType.WindowTitleChanged:
                foreach (var s in sessions)
                {
                    if (s.IsIdle) continue;
                    bool matched = MatchesSessionFilter(trigger, s, allowUnfilteredTitleChange: trigger.Type == TriggerType.WindowTitleChanged);
                    if (matched)
                    {
                        list.Add(FromSession(s, trigger.Summary));
                    }
                }
                break;

            case TriggerType.WindowTitleClosed:
                for (int i = 0; i < sessions.Count - 1; i++)
                {
                    var prev = sessions[i];
                    var next = sessions[i + 1];
                    if (MatchesSessionFilter(trigger, prev, allowUnfilteredTitleChange: false) &&
                        !MatchesSessionFilter(trigger, next, allowUnfilteredTitleChange: false))
                    {
                        list.Add(FromSession(prev, trigger.Summary, timestampOverride: prev.EndTimeLocal));
                    }
                }
                break;

            case TriggerType.ApplicationStarted:
                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
                    var target = SecurityGuard.NormalizeProcessName(trigger.TargetProcessName);
                    if (!string.Equals(s.ProcessName, target, StringComparison.OrdinalIgnoreCase)) continue;
                    bool isGapOrFirst = i == 0 ||
                        !string.Equals(sessions[i - 1].ProcessName, s.ProcessName, StringComparison.OrdinalIgnoreCase) ||
                        (s.StartTimeLocal - sessions[i - 1].EndTimeLocal).TotalMinutes >= 5;
                    if (isGapOrFirst)
                    {
                        list.Add(FromSession(s, $"Inicio {s.ProcessName}"));
                    }
                }
                break;

            case TriggerType.ApplicationClosed:
                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
                    var target = SecurityGuard.NormalizeProcessName(trigger.TargetProcessName);
                    if (!string.Equals(s.ProcessName, target, StringComparison.OrdinalIgnoreCase)) continue;
                    bool isLastOrGap = i == sessions.Count - 1 ||
                        !string.Equals(sessions[i + 1].ProcessName, s.ProcessName, StringComparison.OrdinalIgnoreCase) ||
                        (sessions[i + 1].StartTimeLocal - s.EndTimeLocal).TotalMinutes >= 5;
                    if (isLastOrGap)
                    {
                        list.Add(FromSession(s, $"Cierre {s.ProcessName}", timestampOverride: s.EndTimeLocal));
                    }
                }
                break;

            case TriggerType.IdleTimeReached:
                foreach (var s in sessions.Where(s => s.IsIdle && s.DurationSeconds >= trigger.ThresholdMinutes * 60L))
                {
                    list.Add(FromSession(s, $"Inactividad >= {trigger.ThresholdMinutes}m",
                        timestampOverride: s.StartTimeLocal.AddMinutes(trigger.ThresholdMinutes)));
                }
                break;

            case TriggerType.ActivityResumed:
                for (int i = 1; i < sessions.Count; i++)
                {
                    var prev = sessions[i - 1];
                    var curr = sessions[i];
                    if (prev.IsIdle && !curr.IsIdle && prev.DurationSeconds >= trigger.MinimumIdleMinutesForResume * 60L)
                    {
                        list.Add(FromSession(curr, $"Regreso tras {prev.DurationSeconds / 60}m inactivo"));
                    }
                }
                break;

            case TriggerType.ContinuousActivityReached:
            {
                long runningSecs = 0;
                int thresholdSecs = Math.Max(1, trigger.ThresholdMinutes) * 60;
                foreach (var s in sessions)
                {
                    if (s.IsIdle)
                    {
                        runningSecs = 0;
                        continue;
                    }
                    runningSecs += s.DurationSeconds;
                    if (runningSecs >= thresholdSecs)
                    {
                        list.Add(FromSession(s, $"Actividad continua ({runningSecs / 60}m)", continuousSecs: runningSecs));
                        runningSecs = 0;
                    }
                }
                break;
            }

            case TriggerType.DailyActiveReached:
            {
                foreach (var dayGroup in sessions.Where(s => !s.IsIdle).GroupBy(s => s.StartTimeLocal.Date))
                {
                    long acc = 0;
                    long targetSecs = Math.Max(1, trigger.ThresholdMinutes) * 60L;
                    foreach (var s in dayGroup)
                    {
                        acc += s.DurationSeconds;
                        if (acc >= targetSecs)
                        {
                            list.Add(FromSession(s, $"Meta diaria ({acc / 60}m)", dailySecs: acc));
                            break;
                        }
                    }
                }
                break;
            }

            case TriggerType.Schedule:
                for (var day = startLocal.Date; day <= endLocal.Date; day = day.AddDays(1))
                {
                    if (!ScheduleRecurrenceMatchesDay(trigger, day)) continue;
                    var ts = day.Add(trigger.ScheduleTime);
                    if (ts < startLocal || ts > endLocal) continue;
                    var sample = FindNearestSession(sessions, ts);
                    long daySecs = dailySecondsByDate.TryGetValue(day, out var ds) ? ds : 0;
                    list.Add(CreateSyntheticEvent(ts, $"Horario ({ts:HH:mm})", sample, daySecs));
                }
                break;

            case TriggerType.PeriodicInterval:
            {
                int stepMin = Math.Max(15, trigger.IntervalMinutes); // avoid inflating huge timelines on 1-min intervals
                var dayGroups = sessions.Where(s => !s.IsIdle).GroupBy(s => s.StartTimeLocal.Date);
                foreach (var grp in dayGroups)
                {
                    var minT = grp.Min(s => s.StartTimeLocal);
                    var maxT = grp.Max(s => s.EndTimeLocal);
                    for (var t = minT.AddMinutes(stepMin); t <= maxT && list.Count < 250; t = t.AddMinutes(stepMin))
                    {
                        var sample = FindNearestSession(grp.ToList(), t);
                        list.Add(CreateSyntheticEvent(t, $"Intervalo {trigger.IntervalMinutes}m", sample, grp.Sum(s => s.DurationSeconds)));
                    }
                }
                break;
            }

            default:
                // ManualOnly / hardware / system / plugin events cannot be retroactively observed in activity logs
                realtimeOnly = true;
                var latest = sessions.LastOrDefault(s => !s.IsIdle) ?? sessions.LastOrDefault();
                list.Add(CreateSyntheticEvent(DateTime.Now, trigger.Summary, latest,
                    dailySecondsByDate.TryGetValue(DateTime.Today, out var todaySecs) ? todaySecs : 0));
                break;
        }

        return list;
    }

    private static bool ScheduleRecurrenceMatchesDay(TriggerConfig trigger, DateTime day)
    {
        return trigger.Recurrence switch
        {
            ScheduleRecurrence.Daily => true,
            ScheduleRecurrence.Weekdays => day.DayOfWeek is >= DayOfWeek.Monday and <= DayOfWeek.Friday,
            ScheduleRecurrence.Weekends => day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday,
            ScheduleRecurrence.Weekly => trigger.DaysOfWeek.Count == 0 || trigger.DaysOfWeek.Contains(day.DayOfWeek),
            ScheduleRecurrence.Once => day.Date == DateTime.Today,
            _ => true
        };
    }

    private static bool MatchesSessionFilter(TriggerConfig trigger, ActivitySession s, bool allowUnfilteredTitleChange)
    {
        bool hasFilter = !string.IsNullOrWhiteSpace(trigger.TargetProcessName) ||
                         !string.IsNullOrWhiteSpace(trigger.TargetWindowTitle) ||
                         !string.IsNullOrWhiteSpace(trigger.TargetTabId);
        if (!hasFilter)
        {
            return allowUnfilteredTitleChange;
        }

        if (!string.IsNullOrWhiteSpace(trigger.TargetWindowTitle) || !string.IsNullOrWhiteSpace(trigger.TargetTabId))
        {
            return TextMatchHelper.MatchesWindowFilter(
                s.ProcessName,
                s.WindowTitle ?? string.Empty,
                s.ResolvedTabIdentifier,
                trigger.TargetProcessName,
                trigger.TargetWindowTitle,
                trigger.TargetTabId,
                trigger.TitleMatchMode);
        }

        var normalized = SecurityGuard.NormalizeProcessName(trigger.TargetProcessName);
        return string.Equals(s.ProcessName, normalized, StringComparison.OrdinalIgnoreCase);
    }

    private static ActivitySession? FindNearestSession(List<ActivitySession> sessions, DateTime ts)
    {
        return sessions.FirstOrDefault(s => ts >= s.StartTimeLocal && ts <= s.EndTimeLocal)
            ?? sessions.OrderBy(s => Math.Abs((s.StartTimeLocal - ts).TotalSeconds)).FirstOrDefault();
    }

    private static SimulatedEvent FromSession(
        ActivitySession s,
        string source,
        DateTime? timestampOverride = null,
        long continuousSecs = 0,
        long dailySecs = 0)
    {
        var fg = new ForegroundWindowInfo
        {
            ProcessName = s.ProcessName,
            ApplicationName = s.ApplicationName,
            ExecutablePath = s.ExecutablePath,
            WindowTitle = s.WindowTitle ?? string.Empty,
            TabUniqueId = s.ResolvedTabIdentifier
        };

        var label = string.IsNullOrWhiteSpace(s.WindowTitle)
            ? $"{s.ApplicationName} ({s.ProcessName})"
            : $"{s.ProcessName} · {s.WindowTitle}";

        return new SimulatedEvent(
            timestampOverride ?? s.StartTimeLocal,
            source,
            s.ProcessName,
            label,
            s.IsIdle,
            s.DurationSeconds,
            TimeSpan.FromSeconds(continuousSecs > 0 ? continuousSecs : s.DurationSeconds),
            TimeSpan.FromSeconds(dailySecs > 0 ? dailySecs : s.DurationSeconds),
            fg,
            string.IsNullOrWhiteSpace(s.ProcessName) ? Array.Empty<string>() : new[] { s.ProcessName });
    }

    private static SimulatedEvent CreateSyntheticEvent(
        DateTime timestampLocal,
        string source,
        ActivitySession? sample,
        long dailySecs)
    {
        if (sample is not null)
        {
            return FromSession(sample, source, timestampOverride: timestampLocal, dailySecs: dailySecs);
        }

        return new SimulatedEvent(
            timestampLocal,
            source,
            string.Empty,
            source,
            false,
            0,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(dailySecs),
            null,
            Array.Empty<string>());
    }

    private sealed record SimulatedEvent(
        DateTime TimestampLocal,
        string TriggerSource,
        string ProcessName,
        string MatchedLabel,
        bool IsIdle,
        long DurationSeconds,
        TimeSpan ContinuousActivity,
        TimeSpan DailyActiveDuration,
        ForegroundWindowInfo? WindowInfo,
        IReadOnlyCollection<string> RunningProcesses);
}
