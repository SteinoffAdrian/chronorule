using System.Globalization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class FocusAnalyticsService : IFocusAnalyticsService
{
    private readonly IActivityRepository _activityRepository;
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;

    public FocusAnalyticsService(
        IActivityRepository activityRepository,
        ISettingsService settingsService,
        SecurityGuard? securityGuard = null)
    {
        _activityRepository = activityRepository;
        _settingsService = settingsService;
        _securityGuard = securityGuard ?? new SecurityGuard();
    }

    public async Task<FocusQualitySummary> AnalyzeFocusQualityAsync(
        DateTime startLocal,
        DateTime endLocal,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default)
    {
        var startDay = startLocal.Date;
        var endDay = endLocal.Date < startDay ? startDay : endLocal.Date;
        var settings = _settingsService.Current;

        var rawSessions = await _activityRepository.QuerySessionsAsync(
            startDay,
            endDay,
            categoryId,
            string.IsNullOrWhiteSpace(processFilter) ? null : processFilter.Trim(),
            includeIdle: false,
            limit: 50000,
            ct).ConfigureAwait(false);

        var ordered = rawSessions
            .Where(s => !s.IsIdle && s.DurationSeconds > 0)
            .OrderBy(s => s.StartTimeUtc)
            .ToList();

        var weights = settings.CategoryFocusWeights ?? AppSettings.CreateDefaultCategoryFocusWeights();
        int thresholdMin = Math.Clamp(settings.DeepFocusThresholdMinutes, 10, 240);
        int goalMinutes = Math.Clamp(settings.DailyFocusGoalMinutes, 15, 960);
        long thresholdSeconds = thresholdMin * 60L;
        long goalSeconds = goalMinutes * 60L;

        var (blocks, interruptions, contextSwitches, activeSeconds) = AnalyzeSessionSequence(
            ordered,
            startDay.ToUniversalTime(),
            endDay.AddDays(1).ToUniversalTime(),
            weights,
            thresholdSeconds);

        // Build trend across at least 7 days when viewing a single day, otherwise over the requested range (capped to last 31 days)
        var trendStart = startDay == endDay ? endDay.AddDays(-6) : (endDay - startDay).Days > 30 ? endDay.AddDays(-30) : startDay;
        List<ActivitySession> trendSessions;
        if (trendStart < startDay)
        {
            var extra = await _activityRepository.QuerySessionsAsync(
                trendStart,
                endDay,
                categoryId,
                string.IsNullOrWhiteSpace(processFilter) ? null : processFilter.Trim(),
                includeIdle: false,
                limit: 50000,
                ct).ConfigureAwait(false);
            trendSessions = extra.Where(s => !s.IsIdle && s.DurationSeconds > 0).OrderBy(s => s.StartTimeUtc).ToList();
        }
        else
        {
            trendSessions = ordered;
        }

        var culture = LocalizationManager.GetCulture();
        var dailyTrend = new List<DailyFocusScorePoint>();
        for (var d = trendStart; d <= endDay; d = d.AddDays(1))
        {
            var dStartUtc = d.ToUniversalTime();
            var dEndUtc = d.AddDays(1).ToUniversalTime();
            var dayFiltered = trendSessions
                .Where(s => s.EndTimeUtc > dStartUtc && s.StartTimeUtc < dEndUtc)
                .ToList();

            var dayAnalysis = AnalyzeSessionSequence(dayFiltered, dStartUtc, dEndUtc, weights, thresholdSeconds);
            int dayScore = ComputeFocusScore(dayFiltered, dStartUtc, dEndUtc, dayAnalysis, weights, goalSeconds);
            double dayAvgRec = dayAnalysis.Interruptions.Any(i => i.Recovered)
                ? Math.Round(dayAnalysis.Interruptions.Where(i => i.Recovered).Average(i => i.RecoverySeconds), 1)
                : 0.0;

            dailyTrend.Add(new DailyFocusScorePoint
            {
                DateLocal = d,
                DayLabel = culture.DateTimeFormat.GetAbbreviatedDayName(d.DayOfWeek).ToUpperInvariant(),
                Score = dayScore,
                ActiveSeconds = dayAnalysis.ActiveSeconds,
                DeepFocusMinutes = (int)Math.Round(dayAnalysis.Blocks.Sum(b => b.DurationSeconds) / 60.0),
                DeepBlocksCount = dayAnalysis.Blocks.Count,
                InterruptionsCount = dayAnalysis.Interruptions.Count,
                ContextSwitchesCount = dayAnalysis.ContextSwitches,
                AverageRecoverySeconds = dayAvgRec,
                GoalMet = dayAnalysis.ActiveSeconds >= goalSeconds
            });
        }

        int periodFocusScore = startDay == endDay
            ? dailyTrend.LastOrDefault()?.Score ?? 0
            : (dailyTrend.Count(x => x.ActiveSeconds > 0) > 0
                ? (int)Math.Round(dailyTrend.Where(x => x.ActiveSeconds > 0).Average(x => x.Score))
                : 0);

        var recoveredSecs = interruptions
            .Where(i => i.Recovered)
            .Select(i => (double)i.RecoverySeconds)
            .OrderBy(x => x)
            .ToList();

        double avgRecovery = recoveredSecs.Count > 0 ? Math.Round(recoveredSecs.Average(), 1) : 0.0;
        double medianRecovery = recoveredSecs.Count > 0
            ? (recoveredSecs.Count % 2 == 1
                ? recoveredSecs[recoveredSecs.Count / 2]
                : Math.Round((recoveredSecs[recoveredSecs.Count / 2 - 1] + recoveredSecs[recoveredSecs.Count / 2]) / 2.0, 1))
            : 0.0;

        var (currentStreak, bestStreak, todayGoalMet) = await ComputeGoalStreaksAsync(goalSeconds, ct).ConfigureAwait(false);
        int focusStreak = 0;
        for (int i = dailyTrend.Count - 1; i >= 0; i--)
        {
            if (dailyTrend[i].Score >= 70) focusStreak++;
            else if (i < dailyTrend.Count - 1) break;
        }

        return new FocusQualitySummary
        {
            PeriodStartLocal = startDay,
            PeriodEndLocal = endDay,
            FocusScore = periodFocusScore,
            TotalActiveSeconds = activeSeconds,
            DeepFocusSeconds = blocks.Sum(b => b.DurationSeconds),
            DeepBlocksCount = blocks.Count,
            ContextSwitchesCount = contextSwitches,
            InterruptionsCount = interruptions.Count,
            AverageRecoverySeconds = avgRecovery,
            MedianRecoverySeconds = medianRecovery,
            CurrentGoalStreakDays = currentStreak,
            BestGoalStreakDays = bestStreak,
            CurrentFocusStreakDays = focusStreak,
            DailyGoalMinutes = goalMinutes,
            DailyGoalReachedToday = todayGoalMet,
            DeepBlocks = blocks.OrderByDescending(b => b.StartLocal).ToList(),
            RecentInterruptions = interruptions.OrderByDescending(i => i.OccurredAtLocal).ToList(),
            DailyTrend = dailyTrend
        };
    }

    public async Task<WeeklyHeatmapData> BuildWeeklyHeatmapAsync(
        DateTime endLocal,
        int lookbackDays = 28,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default)
    {
        var endDay = endLocal.Date;
        var startDay = endDay.AddDays(-Math.Clamp(lookbackDays - 1, 6, 90));
        var weights = _settingsService.Current.CategoryFocusWeights ?? AppSettings.CreateDefaultCategoryFocusWeights();

        var sessions = await _activityRepository.QuerySessionsAsync(
            startDay,
            endDay,
            categoryId,
            string.IsNullOrWhiteSpace(processFilter) ? null : processFilter.Trim(),
            includeIdle: false,
            limit: 60000,
            ct).ConfigureAwait(false);

        var totalSecondsGrid = new double[7, 24];
        var focusedSecondsGrid = new double[7, 24];
        var appMinutesPerBucket = new Dictionary<(int DayIdx, int Hour, string App), double>();

        var minLocal = startDay;
        var maxLocal = endDay.AddDays(1);

        foreach (var s in sessions)
        {
            if (s.IsIdle || s.DurationSeconds <= 0) continue;

            var cur = s.StartTimeLocal < minLocal ? minLocal : s.StartTimeLocal;
            var sEnd = s.EndTimeLocal > maxLocal ? maxLocal : s.EndTimeLocal;
            if (sEnd <= cur) continue;

            double weight = ResolveWeight(s.CategoryName, weights);
            bool isFocused = weight >= 1.0;

            while (cur < sEnd)
            {
                var hourFloor = new DateTime(cur.Year, cur.Month, cur.Day, cur.Hour, 0, 0, DateTimeKind.Local);
                var nextHour = hourFloor.AddHours(1);
                var segEnd = sEnd < nextHour ? sEnd : nextHour;
                double secs = (segEnd - cur).TotalSeconds;
                if (secs > 0)
                {
                    int dayIdx = ToMondayFirstIndex(cur.DayOfWeek);
                    int hr = cur.Hour;
                    totalSecondsGrid[dayIdx, hr] += secs;
                    if (isFocused)
                    {
                        focusedSecondsGrid[dayIdx, hr] += secs;
                    }

                    var appName = string.IsNullOrWhiteSpace(s.ApplicationName) ? s.ProcessName : s.ApplicationName;
                    var key = (dayIdx, hr, appName);
                    appMinutesPerBucket.TryGetValue(key, out double prev);
                    appMinutesPerBucket[key] = prev + secs / 60.0;
                }
                cur = segEnd;
            }
        }

        var culture = LocalizationManager.GetCulture();
        double maxMinutes = 0;
        for (int d = 0; d < 7; d++)
        {
            for (int h = 0; h < 24; h++)
            {
                double mins = totalSecondsGrid[d, h] / 60.0;
                if (mins > maxMinutes) maxMinutes = mins;
            }
        }

        var cells = new List<WeeklyHeatmapCell>(7 * 24);
        for (int d = 0; d < 7; d++)
        {
            var dow = FromMondayFirstIndex(d);
            var dayLabel = culture.DateTimeFormat.GetAbbreviatedDayName(dow).ToUpperInvariant();
            for (int h = 0; h < 24; h++)
            {
                double mins = Math.Round(totalSecondsGrid[d, h] / 60.0, 1);
                double focusMins = Math.Round(focusedSecondsGrid[d, h] / 60.0, 1);
                double ratio = mins > 0 ? Math.Clamp(focusMins / mins, 0, 1) : 0;
                double intensity = maxMinutes > 0 ? Math.Clamp(mins / maxMinutes, 0, 1) : 0;

                string topApp = appMinutesPerBucket
                    .Where(kv => kv.Key.DayIdx == d && kv.Key.Hour == h)
                    .OrderByDescending(kv => kv.Value)
                    .Select(kv => kv.Key.App)
                    .FirstOrDefault() ?? string.Empty;

                cells.Add(new WeeklyHeatmapCell
                {
                    DayIndex = d,
                    DayOfWeek = dow,
                    DayLabel = dayLabel,
                    Hour = h,
                    TotalActiveMinutes = mins,
                    FocusedMinutes = focusMins,
                    FocusRatio = Math.Round(ratio, 2),
                    Intensity = Math.Round(intensity, 3),
                    TopApplication = topApp
                });
            }
        }

        return new WeeklyHeatmapData
        {
            StartDateLocal = startDay,
            EndDateLocal = endDay,
            MaxCellMinutes = Math.Round(maxMinutes, 1),
            Cells = cells
        };
    }

    public async Task<PeriodComparisonResult> ComparePeriodsAsync(
        DateTime periodAStartLocal,
        DateTime periodAEndLocal,
        DateTime periodBStartLocal,
        DateTime periodBEndLocal,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default)
    {
        var aStart = periodAStartLocal.Date;
        var aEnd = periodAEndLocal.Date < aStart ? aStart : periodAEndLocal.Date;
        var bStart = periodBStartLocal.Date;
        var bEnd = periodBEndLocal.Date < bStart ? bStart : periodBEndLocal.Date;

        var focusATask = AnalyzeFocusQualityAsync(aStart, aEnd, categoryId, processFilter, ct);
        var focusBTask = AnalyzeFocusQualityAsync(bStart, bEnd, categoryId, processFilter, ct);
        await Task.WhenAll(focusATask, focusBTask).ConfigureAwait(false);

        var focusA = focusATask.Result;
        var focusB = focusBTask.Result;

        var catA = await AggregateCategoriesAsync(aStart, aEnd, categoryId, processFilter, ct).ConfigureAwait(false);
        var catB = await AggregateCategoriesAsync(bStart, bEnd, categoryId, processFilter, ct).ConfigureAwait(false);

        var allCatNames = catA.Keys.Union(catB.Keys, StringComparer.OrdinalIgnoreCase);
        var deltas = new List<CategoryComparisonDelta>();
        foreach (var name in allCatNames)
        {
            catA.TryGetValue(name, out var statA);
            catB.TryGetValue(name, out var statB);
            deltas.Add(new CategoryComparisonDelta
            {
                CategoryName = name,
                ColorHex = statA?.ColorHex ?? statB?.ColorHex ?? "#6366F1",
                PeriodASeconds = statA?.TotalSeconds ?? 0,
                PeriodBSeconds = statB?.TotalSeconds ?? 0
            });
        }

        double deltaPct = focusB.TotalActiveSeconds > 0
            ? Math.Round((focusA.TotalActiveSeconds - focusB.TotalActiveSeconds) * 100.0 / focusB.TotalActiveSeconds, 1)
            : (focusA.TotalActiveSeconds > 0 ? 100.0 : 0.0);

        return new PeriodComparisonResult
        {
            PeriodAStartLocal = aStart,
            PeriodAEndLocal = aEnd,
            PeriodBStartLocal = bStart,
            PeriodBEndLocal = bEnd,
            PeriodAActiveSeconds = focusA.TotalActiveSeconds,
            PeriodBActiveSeconds = focusB.TotalActiveSeconds,
            ActiveDeltaPercent = deltaPct,
            PeriodAFocusScore = focusA.FocusScore,
            PeriodBFocusScore = focusB.FocusScore,
            PeriodADeepMinutes = focusA.DeepFocusMinutes,
            PeriodBDeepMinutes = focusB.DeepFocusMinutes,
            PeriodAInterruptions = focusA.InterruptionsCount,
            PeriodBInterruptions = focusB.InterruptionsCount,
            CategoryDeltas = deltas.OrderByDescending(d => Math.Max(d.PeriodASeconds, d.PeriodBSeconds)).ToList()
        };
    }

    public async Task<IReadOnlyList<UsageInsight>> GenerateInsightsAsync(
        DateTime endLocal,
        int lookbackDays = 21,
        CancellationToken ct = default)
    {
        var endDay = endLocal.Date;
        var startDay = endDay.AddDays(-Math.Clamp(lookbackDays - 1, 3, 60));
        var weights = _settingsService.Current.CategoryFocusWeights ?? AppSettings.CreateDefaultCategoryFocusWeights();

        var sessions = await _activityRepository.QuerySessionsAsync(
            startDay,
            endDay,
            categoryId: null,
            processName: null,
            includeIdle: false,
            limit: 40000,
            ct).ConfigureAwait(false);

        var active = sessions
            .Where(s => !s.IsIdle && s.DurationSeconds > 0)
            .OrderBy(s => s.StartTimeUtc)
            .ToList();

        if (active.Count < 2)
        {
            return Array.Empty<UsageInsight>();
        }

        var heatmap = await BuildWeeklyHeatmapAsync(endDay, lookbackDays, ct: ct).ConfigureAwait(false);
        var insights = new List<UsageInsight>();

        // 1. Peak Focus Window (best 2-hour block)
        var focusedByHour = Enumerable.Range(0, 24)
            .Select(h => new
            {
                Hour = h,
                FocusedMins = heatmap.Cells.Where(c => c.Hour == h).Sum(c => c.FocusedMinutes)
            })
            .ToList();

        double bestPairMins = 0;
        int bestStartHour = 9;
        for (int h = 0; h < 23; h++)
        {
            double pair = focusedByHour[h].FocusedMins + focusedByHour[h + 1].FocusedMins;
            if (pair > bestPairMins)
            {
                bestPairMins = pair;
                bestStartHour = h;
            }
        }

        if (bestPairMins >= 15)
        {
            var draft = CreateValidDraft(new AutomationRule
            {
                Name = LocalizationManager.Format("Insight_RulePeakFocusName", $"{bestStartHour:D2}:00"),
                Description = LocalizationManager.Format("Insight_PeakFocusDesc", bestStartHour, (bestStartHour + 2) % 24),
                IsEnabled = false,
                Priority = 65,
                CooldownSeconds = 3600,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.Schedule,
                    ScheduleTime = new TimeSpan(bestStartHour, 0, 0),
                    Recurrence = ScheduleRecurrence.Weekly,
                    DaysOfWeek = new List<DayOfWeek>
                    {
                        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday
                    }
                },
                Actions = new List<ActionConfig>
                {
                    new() { Order = 0, Type = ActionType.SetFocusAssistMode, FocusAssistEnable = true },
                    new()
                    {
                        Order = 1,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Insight_RulePeakFocusNotifTitle"),
                        NotificationMessage = LocalizationManager.Format("Insight_RulePeakFocusNotifMsg", bestStartHour, (bestStartHour + 2) % 24)
                    }
                }
            });

            insights.Add(new UsageInsight
            {
                Id = "peak-focus-window",
                Kind = UsageInsightKind.PeakFocusHours,
                Title = LocalizationManager.Format("Insight_PeakFocusTitle", bestStartHour, (bestStartHour + 2) % 24),
                Description = LocalizationManager.Format("Insight_PeakFocusDesc", bestStartHour, (bestStartHour + 2) % 24),
                ActionHint = LocalizationManager.Get("Insight_ConvertHintFocusAssist"),
                AccentHex = "#22C55E",
                SuggestedRuleDraft = draft
            });
        }

        // 2. Post-activity distraction pattern (focused/work app -> low-weight app shortly after)
        var transitions = new Dictionary<(string SourceApp, string SourceProc, string TargetApp, string TargetProc, string? TargetTab), int>();
        for (int i = 0; i < active.Count - 1; i++)
        {
            var prev = active[i];
            var next = active[i + 1];
            if (string.Equals(prev.ProcessName, next.ProcessName, StringComparison.OrdinalIgnoreCase)) continue;

            var gap = (next.StartTimeUtc - prev.EndTimeUtc).TotalSeconds;
            if (gap < -5 || gap > 180) continue;

            double wPrev = ResolveWeight(prev.CategoryName, weights);
            double wNext = ResolveWeight(next.CategoryName, weights);
            if (wPrev >= 1.0 && prev.DurationSeconds >= 120 && wNext < 0.7 && next.DurationSeconds >= 20)
            {
                string srcApp = string.IsNullOrWhiteSpace(prev.ApplicationName) ? prev.ProcessName : prev.ApplicationName;
                string tgtApp = string.IsNullOrWhiteSpace(next.ApplicationName) ? next.ProcessName : next.ApplicationName;
                string? tgtTab = !string.IsNullOrWhiteSpace(next.TabIdentifier) ? next.TabIdentifier : null;
                var key = (srcApp, prev.ProcessName, tgtApp, next.ProcessName, tgtTab);
                transitions.TryGetValue(key, out int count);
                transitions[key] = count + 1;
            }
        }

        var topTransition = transitions
            .OrderByDescending(kv => kv.Value)
            .FirstOrDefault();

        if (topTransition.Value >= 2)
        {
            var k = topTransition.Key;
            var draft = CreateValidDraft(new AutomationRule
            {
                Name = LocalizationManager.Format("Insight_RuleDistractionName", k.TargetApp),
                Description = LocalizationManager.Format("Insight_DistractionDesc", k.TargetApp, k.SourceApp, topTransition.Value),
                IsEnabled = false,
                Priority = 60,
                CooldownSeconds = 600,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.ApplicationFocused,
                    TargetProcessName = k.TargetProc,
                    TargetTabId = k.TargetTab ?? string.Empty
                },
                Actions = new List<ActionConfig>
                {
                    new()
                    {
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Insight_RuleDistractionNotifTitle"),
                        NotificationMessage = LocalizationManager.Format("Insight_RuleDistractionNotifMsg", k.TargetApp, k.SourceApp)
                    }
                }
            });

            insights.Add(new UsageInsight
            {
                Id = "post-activity-distraction",
                Kind = UsageInsightKind.PostActivityDistraction,
                Title = LocalizationManager.Format("Insight_DistractionTitle", k.SourceApp, k.TargetApp),
                Description = LocalizationManager.Format("Insight_DistractionDesc", k.TargetApp, k.SourceApp, topTransition.Value),
                ActionHint = LocalizationManager.Get("Insight_ConvertHintDistraction"),
                AccentHex = "#F59E0B",
                SuggestedRuleDraft = draft
            });
        }

        // 3. Peak Interruption Hour
        var (_, interruptions, _, _) = AnalyzeSessionSequence(
            active,
            startDay.ToUniversalTime(),
            endDay.AddDays(1).ToUniversalTime(),
            weights,
            Math.Clamp(_settingsService.Current.DeepFocusThresholdMinutes, 10, 240) * 60L);

        var peakInterruptionHour = interruptions
            .GroupBy(x => x.OccurredAtLocal.Hour)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();

        if (peakInterruptionHour is not null && peakInterruptionHour.Count() >= 2)
        {
            int hr = peakInterruptionHour.Key;
            var draft = CreateValidDraft(new AutomationRule
            {
                Name = LocalizationManager.Format("Insight_RuleInterruptionHourName", $"{hr:D2}:00"),
                Description = LocalizationManager.Format("Insight_InterruptionHourDesc", hr, peakInterruptionHour.Count()),
                IsEnabled = false,
                Priority = 70,
                CooldownSeconds = 3600,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.Schedule,
                    ScheduleTime = new TimeSpan(hr, 0, 0),
                    Recurrence = ScheduleRecurrence.Daily
                },
                Actions = new List<ActionConfig>
                {
                    new() { Order = 0, Type = ActionType.SetFocusAssistMode, FocusAssistEnable = true },
                    new()
                    {
                        Order = 1,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Insight_RuleInterruptionNotifTitle"),
                        NotificationMessage = LocalizationManager.Format("Insight_RuleInterruptionNotifMsg", hr)
                    }
                }
            });

            insights.Add(new UsageInsight
            {
                Id = "peak-interruption-hour",
                Kind = UsageInsightKind.PeakInterruptionHour,
                Title = LocalizationManager.Format("Insight_InterruptionHourTitle", hr),
                Description = LocalizationManager.Format("Insight_InterruptionHourDesc", hr, peakInterruptionHour.Count()),
                ActionHint = LocalizationManager.Get("Insight_ConvertHintShield"),
                AccentHex = "#EF4444",
                SuggestedRuleDraft = draft
            });
        }

        // 4. Strongest vs Weakest Day Pattern
        var dayTotals = heatmap.Cells
            .GroupBy(c => c.DayIndex)
            .Select(g => new
            {
                DayIndex = g.Key,
                Label = g.First().DayLabel,
                DayOfWeek = g.First().DayOfWeek,
                FocusedMins = g.Sum(c => c.FocusedMinutes),
                TotalMins = g.Sum(c => c.TotalActiveMinutes)
            })
            .Where(x => x.TotalMins > 0)
            .ToList();

        if (dayTotals.Count >= 2)
        {
            var strongest = dayTotals.OrderByDescending(x => x.FocusedMins).First();
            var weakest = dayTotals.OrderBy(x => x.FocusedMins).First();
            if (strongest.DayIndex != weakest.DayIndex)
            {
                var draft = CreateValidDraft(new AutomationRule
                {
                    Name = LocalizationManager.Format("Insight_RuleWeakDayName", weakest.Label),
                    Description = LocalizationManager.Format("Insight_DayPatternDesc", strongest.Label, Math.Round(strongest.FocusedMins), weakest.Label),
                    IsEnabled = false,
                    Priority = 50,
                    CooldownSeconds = 3600,
                    Trigger = new TriggerConfig
                    {
                        Type = TriggerType.Schedule,
                        ScheduleTime = new TimeSpan(9, 30, 0),
                        Recurrence = ScheduleRecurrence.Weekly,
                        DaysOfWeek = new List<DayOfWeek> { weakest.DayOfWeek }
                    },
                    Actions = new List<ActionConfig>
                    {
                        new()
                        {
                            Order = 0,
                            Type = ActionType.ShowNotification,
                            NotificationTitle = LocalizationManager.Format("Insight_RuleWeakDayNotifTitle", weakest.Label),
                            NotificationMessage = LocalizationManager.Get("Insight_RuleWeakDayNotifMsg")
                        }
                    }
                });

                insights.Add(new UsageInsight
                {
                    Id = "strongest-day-pattern",
                    Kind = UsageInsightKind.StrongestDayPattern,
                    Title = LocalizationManager.Format("Insight_DayPatternTitle", strongest.Label),
                    Description = LocalizationManager.Format("Insight_DayPatternDesc", strongest.Label, Math.Round(strongest.FocusedMins), weakest.Label),
                    ActionHint = LocalizationManager.Get("Insight_ConvertHintDayNudge"),
                    AccentHex = "#6366F1",
                    SuggestedRuleDraft = draft
                });
            }
        }

        return insights;
    }

    private AutomationRule? CreateValidDraft(AutomationRule candidate)
    {
        var check = _securityGuard.ValidateRule(candidate);
        return check.IsValid ? candidate : null;
    }

    private async Task<Dictionary<string, CategoryUsageStat>> AggregateCategoriesAsync(
        DateTime startDay,
        DateTime endDay,
        long? categoryId,
        string? processFilter,
        CancellationToken ct)
    {
        var map = new Dictionary<string, CategoryUsageStat>(StringComparer.OrdinalIgnoreCase);
        bool excludeIdle = _settingsService.Current.ExcludeIdleFromStatistics;
        for (var d = startDay; d <= endDay; d = d.AddDays(1))
        {
            var daily = await _activityRepository.GetDailyStatsAsync(d, categoryId, processFilter, excludeIdle, ct).ConfigureAwait(false);
            foreach (var cat in daily.CategoryDistribution)
            {
                if (!map.TryGetValue(cat.CategoryName, out var acc))
                {
                    acc = new CategoryUsageStat
                    {
                        CategoryId = cat.CategoryId,
                        CategoryName = cat.CategoryName,
                        ColorHex = cat.ColorHex
                    };
                    map[cat.CategoryName] = acc;
                }
                acc.TotalSeconds += cat.TotalSeconds;
                acc.SessionCount += cat.SessionCount;
            }
        }
        return map;
    }

    private async Task<(int CurrentStreak, int BestStreak, bool TodayGoalMet)> ComputeGoalStreaksAsync(long goalSeconds, CancellationToken ct)
    {
        var rows = await _activityRepository.ExportDailySummariesAsync(maxDays: 365, ct: ct).ConfigureAwait(false);
        var activeByDate = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var r in rows)
        {
            if (r.IsIdle) continue;
            activeByDate.TryGetValue(r.DateLocal, out long acc);
            activeByDate[r.DateLocal] = acc + r.TotalSeconds;
        }

        var todayKey = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        bool todayMet = activeByDate.TryGetValue(todayKey, out long todaySecs) && todaySecs >= goalSeconds;

        int currentStreak = 0;
        var cursor = todayMet ? DateTime.Today : DateTime.Today.AddDays(-1);
        for (int i = 0; i < 365; i++)
        {
            var key = cursor.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (activeByDate.TryGetValue(key, out long secs) && secs >= goalSeconds)
            {
                currentStreak++;
            }
            else
            {
                break;
            }
        }

        int bestStreak = currentStreak;
        int running = 0;
        var oldest = DateTime.Today.AddDays(-364);
        for (var d = oldest; d <= DateTime.Today; d = d.AddDays(1))
        {
            var key = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (activeByDate.TryGetValue(key, out long secs) && secs >= goalSeconds)
            {
                running++;
                if (running > bestStreak) bestStreak = running;
            }
            else
            {
                running = 0;
            }
        }

        return (currentStreak, bestStreak, todayMet);
    }

    private static (
        List<DeepFocusBlock> Blocks,
        List<InterruptionEvent> Interruptions,
        int ContextSwitches,
        long ActiveSeconds)
        AnalyzeSessionSequence(
            List<ActivitySession> sessions,
            DateTime windowStartUtc,
            DateTime windowEndUtc,
            IReadOnlyDictionary<string, double> weights,
            long deepFocusThresholdSeconds)
    {
        var blocks = new List<DeepFocusBlock>();
        var interruptions = new List<InterruptionEvent>();
        int contextSwitches = 0;
        long totalActiveSeconds = 0;

        var clipped = new List<(ActivitySession Session, DateTime StartUtc, DateTime EndUtc, long Seconds, double Weight)>();
        foreach (var s in sessions)
        {
            var sUtc = s.StartTimeUtc > windowStartUtc ? s.StartTimeUtc : windowStartUtc;
            var eUtc = s.EndTimeUtc < windowEndUtc ? s.EndTimeUtc : windowEndUtc;
            if (eUtc <= sUtc) continue;
            long secs = Math.Max(1, (long)Math.Round((eUtc - sUtc).TotalSeconds));
            clipped.Add((s, sUtc, eUtc, secs, ResolveWeight(s.CategoryName, weights)));
            totalActiveSeconds += secs;
        }

        if (clipped.Count == 0)
        {
            return (blocks, interruptions, 0, 0);
        }

        // 1. Context switches & interruptions with recovery tracking
        long focusRunSeconds = 0;
        ActivitySession? activeFocusAnchor = null;
        int pendingInterruptionIdx = -1;

        for (int i = 0; i < clipped.Count; i++)
        {
            var cur = clipped[i];
            if (i > 0)
            {
                var prev = clipped[i - 1];
                var gap = (cur.StartUtc - prev.EndUtc).TotalSeconds;
                if (gap <= 180 && !string.Equals(prev.Session.ProcessName, cur.Session.ProcessName, StringComparison.OrdinalIgnoreCase))
                {
                    contextSwitches++;
                }
            }

            if (cur.Weight >= 1.0)
            {
                // User returned to focused activity -> close pending interruption recovery if any
                if (pendingInterruptionIdx >= 0)
                {
                    var pending = interruptions[pendingInterruptionIdx];
                    var recSecs = (long)Math.Max(0, Math.Round((cur.StartUtc.ToLocalTime() - pending.OccurredAtLocal).TotalSeconds));
                    pending.RecoverySeconds = recSecs;
                    pending.Recovered = true;
                    pendingInterruptionIdx = -1;
                }

                focusRunSeconds += cur.Seconds;
                activeFocusAnchor = cur.Session;
            }
            else if (cur.Weight < 0.7)
            {
                if (focusRunSeconds >= 120 && activeFocusAnchor is not null && cur.Seconds >= 15)
                {
                    interruptions.Add(new InterruptionEvent
                    {
                        OccurredAtLocal = cur.StartUtc.ToLocalTime(),
                        FromProcessName = activeFocusAnchor.ProcessName,
                        FromApplicationName = activeFocusAnchor.ApplicationName,
                        FromCategoryName = activeFocusAnchor.CategoryName,
                        ToProcessName = cur.Session.ProcessName,
                        ToApplicationName = cur.Session.ApplicationName,
                        ToCategoryName = cur.Session.CategoryName
                    });
                    pendingInterruptionIdx = interruptions.Count - 1;
                }
                focusRunSeconds = 0;
            }
        }

        // 2. Deep Focus Blocks (continuous focused runs >= threshold)
        DateTime? blockStartUtc = null;
        DateTime blockEndUtc = DateTime.MinValue;
        long blockFocusedSecs = 0;
        int blockMicroInterruptions = 0;
        var appDurationInBlock = new Dictionary<string, (long Secs, ActivitySession Sample)>(StringComparer.OrdinalIgnoreCase);

        void FlushBlock()
        {
            if (blockStartUtc.HasValue && blockFocusedSecs >= deepFocusThresholdSeconds && appDurationInBlock.Count > 0)
            {
                var primary = appDurationInBlock.Values.OrderByDescending(v => v.Secs).First().Sample;
                blocks.Add(new DeepFocusBlock
                {
                    StartLocal = blockStartUtc.Value.ToLocalTime(),
                    EndLocal = blockEndUtc.ToLocalTime(),
                    DurationSeconds = blockFocusedSecs,
                    PrimaryProcessName = primary.ProcessName,
                    PrimaryApplicationName = primary.ApplicationName,
                    CategoryName = primary.CategoryName,
                    CategoryColorHex = primary.CategoryColorHex,
                    InterruptionsInside = blockMicroInterruptions
                });
            }
            blockStartUtc = null;
            blockEndUtc = DateTime.MinValue;
            blockFocusedSecs = 0;
            blockMicroInterruptions = 0;
            appDurationInBlock.Clear();
        }

        foreach (var item in clipped)
        {
            bool fitsBlock = item.Weight >= 0.9;
            bool microJitter = !fitsBlock && item.Seconds <= 15 && blockStartUtc.HasValue;

            if (blockStartUtc.HasValue)
            {
                double gapSecs = (item.StartUtc - blockEndUtc).TotalSeconds;
                if (gapSecs > 60 || (!fitsBlock && !microJitter))
                {
                    FlushBlock();
                }
            }

            if (fitsBlock)
            {
                blockStartUtc ??= item.StartUtc;
                blockEndUtc = item.EndUtc > blockEndUtc ? item.EndUtc : blockEndUtc;
                blockFocusedSecs += item.Seconds;

                var key = item.Session.ProcessName;
                appDurationInBlock.TryGetValue(key, out var existing);
                appDurationInBlock[key] = (existing.Secs + item.Seconds, item.Session);
            }
            else if (microJitter)
            {
                blockMicroInterruptions++;
                blockEndUtc = item.EndUtc > blockEndUtc ? item.EndUtc : blockEndUtc;
            }
        }
        FlushBlock();

        return (blocks, interruptions, contextSwitches, totalActiveSeconds);
    }

    private static int ComputeFocusScore(
        List<ActivitySession> sessions,
        DateTime windowStartUtc,
        DateTime windowEndUtc,
        (List<DeepFocusBlock> Blocks, List<InterruptionEvent> Interruptions, int ContextSwitches, long ActiveSeconds) analysis,
        IReadOnlyDictionary<string, double> weights,
        long goalSeconds)
    {
        if (analysis.ActiveSeconds <= 0)
        {
            return 0;
        }

        double weightedSum = 0;
        foreach (var s in sessions)
        {
            var sUtc = s.StartTimeUtc > windowStartUtc ? s.StartTimeUtc : windowStartUtc;
            var eUtc = s.EndTimeUtc < windowEndUtc ? s.EndTimeUtc : windowEndUtc;
            if (eUtc <= sUtc) continue;
            double secs = (eUtc - sUtc).TotalSeconds;
            weightedSum += secs * ResolveWeight(s.CategoryName, weights);
        }

        double productivityRatio = Math.Clamp(weightedSum / (analysis.ActiveSeconds * 1.35), 0.0, 1.0);
        double productivityPts = productivityRatio * 45.0;

        long deepSeconds = analysis.Blocks.Sum(b => b.DurationSeconds);
        double deepRatio = Math.Clamp(deepSeconds / Math.Max(1.0, goalSeconds * 0.70), 0.0, 1.0);
        double deepPts = deepRatio * 30.0;

        double goalRatio = Math.Clamp(analysis.ActiveSeconds / (double)Math.Max(1L, goalSeconds), 0.0, 1.0);
        double goalPts = goalRatio * 25.0;

        double activeHours = Math.Max(0.25, analysis.ActiveSeconds / 3600.0);
        double switchesPerHour = analysis.ContextSwitches / activeHours;
        double penalty = Math.Min(18.0, analysis.Interruptions.Count * 3.0 + Math.Max(0.0, switchesPerHour - 14.0) * 0.8);

        return (int)Math.Clamp(Math.Round(productivityPts + deepPts + goalPts - penalty), 0, 100);
    }

    public static double ResolveWeight(string? categoryName, IReadOnlyDictionary<string, double> weights)
    {
        if (string.IsNullOrWhiteSpace(categoryName))
        {
            return 1.0;
        }

        return weights.TryGetValue(categoryName.Trim(), out double w)
            ? Math.Clamp(w, 0.0, 2.0)
            : 1.0;
    }

    private static int ToMondayFirstIndex(DayOfWeek dow) => ((int)dow + 6) % 7;

    private static DayOfWeek FromMondayFirstIndex(int index) => (DayOfWeek)((index + 1) % 7);
}
