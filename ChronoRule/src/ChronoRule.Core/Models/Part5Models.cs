namespace ChronoRule.Core.Models;

public sealed class DeepFocusBlock
{
    public DateTime StartLocal { get; set; }
    public DateTime EndLocal { get; set; }
    public long DurationSeconds { get; set; }
    public int DurationMinutes => (int)Math.Round(DurationSeconds / 60.0);
    public string PrimaryProcessName { get; set; } = string.Empty;
    public string PrimaryApplicationName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public string CategoryColorHex { get; set; } = "#6366F1";
    public int InterruptionsInside { get; set; }
    public string TimeRangeText => $"{StartLocal:HH:mm} - {EndLocal:HH:mm}";
}

public sealed class InterruptionEvent
{
    public DateTime OccurredAtLocal { get; set; }
    public string FromProcessName { get; set; } = string.Empty;
    public string FromApplicationName { get; set; } = string.Empty;
    public string FromCategoryName { get; set; } = string.Empty;
    public string ToProcessName { get; set; } = string.Empty;
    public string ToApplicationName { get; set; } = string.Empty;
    public string ToCategoryName { get; set; } = string.Empty;
    public long RecoverySeconds { get; set; }
    public bool Recovered { get; set; }
}

public sealed class DailyFocusScorePoint
{
    public DateTime DateLocal { get; set; }
    public string DayLabel { get; set; } = string.Empty;
    public string DateText => DateLocal.ToString("dd/MM");
    public int Score { get; set; }
    public long ActiveSeconds { get; set; }
    public int ActiveMinutes => (int)Math.Round(ActiveSeconds / 60.0);
    public int DeepFocusMinutes { get; set; }
    public int DeepBlocksCount { get; set; }
    public int InterruptionsCount { get; set; }
    public int ContextSwitchesCount { get; set; }
    public double AverageRecoverySeconds { get; set; }
    public bool GoalMet { get; set; }
}

public sealed class FocusQualitySummary
{
    public DateTime PeriodStartLocal { get; set; }
    public DateTime PeriodEndLocal { get; set; }
    public int FocusScore { get; set; }
    public long TotalActiveSeconds { get; set; }
    public long DeepFocusSeconds { get; set; }
    public int DeepFocusMinutes => (int)Math.Round(DeepFocusSeconds / 60.0);
    public int DeepBlocksCount { get; set; }
    public int ContextSwitchesCount { get; set; }
    public int InterruptionsCount { get; set; }
    public double AverageRecoverySeconds { get; set; }
    public double MedianRecoverySeconds { get; set; }
    public int CurrentGoalStreakDays { get; set; }
    public int BestGoalStreakDays { get; set; }
    public int CurrentFocusStreakDays { get; set; }
    public int DailyGoalMinutes { get; set; }
    public bool DailyGoalReachedToday { get; set; }
    public List<DeepFocusBlock> DeepBlocks { get; set; } = new();
    public List<InterruptionEvent> RecentInterruptions { get; set; } = new();
    public List<DailyFocusScorePoint> DailyTrend { get; set; } = new();
}

public sealed class WeeklyHeatmapCell
{
    public int DayIndex { get; set; } // 0 = Monday .. 6 = Sunday
    public DayOfWeek DayOfWeek { get; set; }
    public string DayLabel { get; set; } = string.Empty;
    public int Hour { get; set; } // 0 .. 23
    public double TotalActiveMinutes { get; set; }
    public double FocusedMinutes { get; set; }
    public double FocusRatio { get; set; }
    public double Intensity { get; set; } // Normalized 0.0 .. 1.0
    public string TopApplication { get; set; } = string.Empty;
}

public sealed class WeeklyHeatmapData
{
    public DateTime StartDateLocal { get; set; }
    public DateTime EndDateLocal { get; set; }
    public double MaxCellMinutes { get; set; }
    public List<WeeklyHeatmapCell> Cells { get; set; } = new();
}

public sealed class CategoryComparisonDelta
{
    public string CategoryName { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#6366F1";
    public long PeriodASeconds { get; set; }
    public long PeriodBSeconds { get; set; }
    public long DeltaSeconds => PeriodASeconds - PeriodBSeconds;
}

public sealed class PeriodComparisonResult
{
    public DateTime PeriodAStartLocal { get; set; }
    public DateTime PeriodAEndLocal { get; set; }
    public DateTime PeriodBStartLocal { get; set; }
    public DateTime PeriodBEndLocal { get; set; }
    public long PeriodAActiveSeconds { get; set; }
    public long PeriodBActiveSeconds { get; set; }
    public long ActiveDeltaSeconds => PeriodAActiveSeconds - PeriodBActiveSeconds;
    public double ActiveDeltaPercent { get; set; }
    public int PeriodAFocusScore { get; set; }
    public int PeriodBFocusScore { get; set; }
    public int FocusScoreDelta => PeriodAFocusScore - PeriodBFocusScore;
    public int PeriodADeepMinutes { get; set; }
    public int PeriodBDeepMinutes { get; set; }
    public int PeriodAInterruptions { get; set; }
    public int PeriodBInterruptions { get; set; }
    public List<CategoryComparisonDelta> CategoryDeltas { get; set; } = new();
}

public enum UsageInsightKind
{
    PeakFocusHours = 0,
    PostActivityDistraction = 1,
    PeakInterruptionHour = 2,
    StrongestDayPattern = 3
}

public sealed class UsageInsight
{
    public string Id { get; set; } = string.Empty;
    public UsageInsightKind Kind { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ActionHint { get; set; } = string.Empty;
    public string AccentHex { get; set; } = "#6366F1";
    public AutomationRule? SuggestedRuleDraft { get; set; }
    public bool CanConvertToRule => SuggestedRuleDraft is not null;
}

public static class DashboardCardIds
{
    public const string FocusToday = "focus_today";
    public const string ActiveMode = "active_mode";
    public const string UpcomingRules = "upcoming_rules";
    public const string RecentErrors = "recent_errors";
    public const string AppHealth = "app_health";
    public const string Insights = "insights";

    public static IReadOnlyList<string> DefaultOrder { get; } = new[]
    {
        FocusToday,
        ActiveMode,
        UpcomingRules,
        RecentErrors,
        AppHealth,
        Insights
    };
}

public sealed class DashboardCardConfig
{
    public string CardId { get; set; } = string.Empty;
    public bool IsVisible { get; set; } = true;
    public int Order { get; set; }

    public DashboardCardConfig Clone() => new()
    {
        CardId = CardId,
        IsVisible = IsVisible,
        Order = Order
    };
}

public sealed class UsageReportDocument
{
    public string Kind { get; set; } = "Daily";
    public string Title { get; set; } = string.Empty;
    public DateTime GeneratedAtLocal { get; set; } = DateTime.Now;
    public string PlainTextSummary { get; set; } = string.Empty;
    public string MarkdownContent { get; set; } = string.Empty;
    public string HtmlContent { get; set; } = string.Empty;
    public string? SavedFilePath { get; set; }
}

public enum CommandPaletteCategory
{
    Navigation = 0,
    CommandCenter = 1,
    Profile = 2,
    Rule = 3,
    System = 4
}

public sealed class CommandPaletteItem
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string CategoryLabel { get; set; } = string.Empty;
    public string ShortcutHint { get; set; } = string.Empty;
    public CommandPaletteCategory Category { get; set; }
    public string SearchKeywords { get; set; } = string.Empty;
    public Func<Task> ExecuteAsync { get; set; } = () => Task.CompletedTask;
}

public static class CommandPaletteFilter
{
    public static IReadOnlyList<CommandPaletteItem> Filter(IReadOnlyList<CommandPaletteItem> source, string? query)
    {
        if (source.Count == 0 || string.IsNullOrWhiteSpace(query))
        {
            return source;
        }

        var tokens = query.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return source
            .Where(item =>
            {
                string haystack = $"{item.Title} {item.Subtitle} {item.CategoryLabel} {item.SearchKeywords}";
                return tokens.All(t => haystack.Contains(t, StringComparison.OrdinalIgnoreCase));
            })
            .ToList();
    }
}

