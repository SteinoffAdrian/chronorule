using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.App.ViewModels;

public sealed class WeeklyBarPointViewModel
{
    public string DayLabel { get; init; } = string.Empty;
    public string DateText { get; init; } = string.Empty;
    public long ActiveSeconds { get; init; }
    public long IdleSeconds { get; init; }
    public int SessionCount { get; init; }
    public double BarHeight { get; init; }
}

public sealed class ComparisonCategoryItem
{
    public string CategoryName { get; init; } = string.Empty;
    public string ColorHex { get; init; } = "#6366F1";
    public long PeriodASeconds { get; init; }
    public long PeriodBSeconds { get; init; }
    public string DeltaText { get; init; } = "0s";
    public bool IsPositiveDelta { get; init; }
}

public sealed class StatisticsViewModel : ObservableObject
{
    private readonly IActivityRepository _activityRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ISettingsService _settingsService;
    private readonly IAppLogger _logger;
    private readonly IFocusAnalyticsService? _focusAnalytics;
    private readonly IUsageReportService? _usageReportService;
    private Func<AutomationRule, Task>? _createRuleHandler;

    private bool _isDailyView = true;
    private DateTime _selectedDate = DateTime.Today;
    private CategoryFilterOption? _selectedCategoryFilter;
    private string _processFilter = string.Empty;

    private long _totalActiveSeconds;
    private long _totalIdleSeconds;
    private int _totalSessions;
    private string _periodTitle = string.Empty;
    private string _weeklyTrendText = string.Empty;
    private bool _isTrendPositive;
    private string _feedbackMessage = string.Empty;

    // v4 Part 5: Focus quality & patterns
    private int _focusScore;
    private int _deepBlocksCount;
    private int _deepFocusMinutes;
    private int _contextSwitchesCount;
    private int _interruptionsCount;
    private string _averageRecoveryText = "0s";
    private int _currentGoalStreakDays;
    private int _bestGoalStreakDays;
    private IReadOnlyList<DailyFocusScorePoint> _focusTrendPoints = Array.Empty<DailyFocusScorePoint>();
    private WeeklyHeatmapData? _weeklyHeatmap;

    // v4 Part 5: Free Period Comparison
    private DateTime _comparePeriodAStart = DateTime.Today.AddDays(-6);
    private DateTime _comparePeriodAEnd = DateTime.Today;
    private DateTime _comparePeriodBStart = DateTime.Today.AddDays(-13);
    private DateTime _comparePeriodBEnd = DateTime.Today.AddDays(-7);
    private PeriodComparisonResult? _comparisonResult;
    private string _comparisonSummaryText = string.Empty;
    private int _loadingDepth;

    public ObservableCollection<CategoryFilterOption> CategoryFilters { get; } = new();
    public ObservableCollection<AppUsageStat> TopApplications { get; } = new();
    public ObservableCollection<CategoryUsageStat> CategoryDistribution { get; } = new();
    public ObservableCollection<WeeklyBarPointViewModel> WeeklyBreakdown { get; } = new();
    public ObservableCollection<DeepFocusBlock> DeepBlocks { get; } = new();
    public ObservableCollection<UsageInsight> Insights { get; } = new();
    public ObservableCollection<ComparisonCategoryItem> ComparisonCategories { get; } = new();

    public bool HasFocusAnalytics => _focusAnalytics is not null;
    public bool HasComparisonResult => _comparisonResult is not null;
    public bool IsLoading => _loadingDepth > 0;
    public bool IsPeriodEmpty => !IsLoading && TotalSessions == 0 && TopApplications.Count == 0;

    public bool IsDailyView
    {
        get => _isDailyView;
        set
        {
            if (SetProperty(ref _isDailyView, value))
            {
                OnPropertyChanged(nameof(IsWeeklyView));
                _ = RefreshStatsAsync();
            }
        }
    }

    public bool IsWeeklyView => !IsDailyView;

    public DateTime SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (SetProperty(ref _selectedDate, value))
            {
                _ = RefreshStatsAsync();
            }
        }
    }

    public CategoryFilterOption? SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set => SetProperty(ref _selectedCategoryFilter, value);
    }

    public string ProcessFilter
    {
        get => _processFilter;
        set => SetProperty(ref _processFilter, value);
    }

    public long TotalActiveSeconds
    {
        get => _totalActiveSeconds;
        private set => SetProperty(ref _totalActiveSeconds, value);
    }

    public long TotalIdleSeconds
    {
        get => _totalIdleSeconds;
        private set => SetProperty(ref _totalIdleSeconds, value);
    }

    public int TotalSessions
    {
        get => _totalSessions;
        private set
        {
            if (SetProperty(ref _totalSessions, value))
            {
                OnPropertyChanged(nameof(TotalSessionsDisplay));
            }
        }
    }

    public string TotalSessionsDisplay => LocalizationManager.Format("Stat_SessionsBadgeFormat", TotalSessions);

    public string PeriodTitle
    {
        get => _periodTitle;
        private set => SetProperty(ref _periodTitle, value);
    }

    public string WeeklyTrendText
    {
        get => _weeklyTrendText;
        private set => SetProperty(ref _weeklyTrendText, value);
    }

    public bool IsTrendPositive
    {
        get => _isTrendPositive;
        private set => SetProperty(ref _isTrendPositive, value);
    }

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        private set => SetProperty(ref _feedbackMessage, value);
    }

    public int FocusScore
    {
        get => _focusScore;
        private set
        {
            if (SetProperty(ref _focusScore, value))
            {
                OnPropertyChanged(nameof(FocusScoreDisplay));
            }
        }
    }

    public string FocusScoreDisplay => $"{FocusScore}/100";

    public int DeepBlocksCount
    {
        get => _deepBlocksCount;
        private set
        {
            if (SetProperty(ref _deepBlocksCount, value))
            {
                OnPropertyChanged(nameof(DeepBlocksDisplay));
            }
        }
    }

    public int DeepFocusMinutes
    {
        get => _deepFocusMinutes;
        private set
        {
            if (SetProperty(ref _deepFocusMinutes, value))
            {
                OnPropertyChanged(nameof(DeepBlocksDisplay));
            }
        }
    }

    public string DeepBlocksDisplay => $"{DeepBlocksCount} ({DeepFocusMinutes}m)";

    public int ContextSwitchesCount
    {
        get => _contextSwitchesCount;
        private set
        {
            if (SetProperty(ref _contextSwitchesCount, value))
            {
                OnPropertyChanged(nameof(InterruptionsDisplay));
            }
        }
    }

    public int InterruptionsCount
    {
        get => _interruptionsCount;
        private set
        {
            if (SetProperty(ref _interruptionsCount, value))
            {
                OnPropertyChanged(nameof(InterruptionsDisplay));
            }
        }
    }

    public string InterruptionsDisplay => $"{InterruptionsCount} · {ContextSwitchesCount}";

    public string AverageRecoveryText
    {
        get => _averageRecoveryText;
        private set => SetProperty(ref _averageRecoveryText, value);
    }

    public int CurrentGoalStreakDays
    {
        get => _currentGoalStreakDays;
        private set
        {
            if (SetProperty(ref _currentGoalStreakDays, value))
            {
                OnPropertyChanged(nameof(GoalStreakDisplay));
            }
        }
    }

    public int BestGoalStreakDays
    {
        get => _bestGoalStreakDays;
        private set
        {
            if (SetProperty(ref _bestGoalStreakDays, value))
            {
                OnPropertyChanged(nameof(GoalStreakDisplay));
            }
        }
    }

    public string GoalStreakDisplay => LocalizationManager.Format("Stat_StreakSummaryFormat", CurrentGoalStreakDays, BestGoalStreakDays);

    public IReadOnlyList<DailyFocusScorePoint> FocusTrendPoints
    {
        get => _focusTrendPoints;
        private set => SetProperty(ref _focusTrendPoints, value);
    }

    public WeeklyHeatmapData? WeeklyHeatmap
    {
        get => _weeklyHeatmap;
        private set => SetProperty(ref _weeklyHeatmap, value);
    }

    public DateTime ComparePeriodAStart
    {
        get => _comparePeriodAStart;
        set => SetProperty(ref _comparePeriodAStart, value);
    }

    public DateTime ComparePeriodAEnd
    {
        get => _comparePeriodAEnd;
        set => SetProperty(ref _comparePeriodAEnd, value);
    }

    public DateTime ComparePeriodBStart
    {
        get => _comparePeriodBStart;
        set => SetProperty(ref _comparePeriodBStart, value);
    }

    public DateTime ComparePeriodBEnd
    {
        get => _comparePeriodBEnd;
        set => SetProperty(ref _comparePeriodBEnd, value);
    }

    public PeriodComparisonResult? ComparisonResult
    {
        get => _comparisonResult;
        private set
        {
            if (SetProperty(ref _comparisonResult, value))
            {
                OnPropertyChanged(nameof(HasComparisonResult));
            }
        }
    }

    public string ComparisonSummaryText
    {
        get => _comparisonSummaryText;
        private set => SetProperty(ref _comparisonSummaryText, value);
    }

    public ICommand RefreshCommand { get; }
    public ICommand SelectDailyCommand { get; }
    public ICommand SelectWeeklyCommand { get; }
    public ICommand PreviousPeriodCommand { get; }
    public ICommand NextPeriodCommand { get; }
    public ICommand GoTodayCommand { get; }
    public ICommand CopyReportCommand { get; }
    public ICommand ExportReadableReportCommand { get; }
    public ICommand ExportEnhancedCsvCommand { get; }
    public ICommand ComparePeriodsCommand { get; }
    public ICommand ConvertInsightToRuleCommand { get; }

    public StatisticsViewModel(
        IActivityRepository activityRepository,
        ICategoryRepository categoryRepository,
        ISettingsService settingsService,
        IAppLogger logger,
        IFocusAnalyticsService? focusAnalytics = null,
        IUsageReportService? usageReportService = null)
    {
        _activityRepository = activityRepository;
        _categoryRepository = categoryRepository;
        _settingsService = settingsService;
        _logger = logger;
        _focusAnalytics = focusAnalytics;
        _usageReportService = usageReportService;

        RefreshCommand = new AsyncRelayCommand(RefreshStatsAsync);
        SelectDailyCommand = new RelayCommand(() => IsDailyView = true);
        SelectWeeklyCommand = new RelayCommand(() => IsDailyView = false);
        PreviousPeriodCommand = new RelayCommand(() => SelectedDate = SelectedDate.AddDays(IsDailyView ? -1 : -7));
        NextPeriodCommand = new RelayCommand(() => SelectedDate = SelectedDate.AddDays(IsDailyView ? 1 : 7));
        GoTodayCommand = new AsyncRelayCommand(GoTodayAsync);
        CopyReportCommand = new AsyncRelayCommand(CopyReportToClipboardAsync);
        ExportReadableReportCommand = new AsyncRelayCommand(ExportReadableReportAsync);
        ExportEnhancedCsvCommand = new AsyncRelayCommand(ExportEnhancedCsvAsync);
        ComparePeriodsCommand = new AsyncRelayCommand(ComparePeriodsAsync);
        ConvertInsightToRuleCommand = new AsyncRelayCommand(p => ConvertInsightToRuleAsync(p as UsageInsight));

        LocalizationManager.LanguageChanged += (_, _) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                OnPropertyChanged(nameof(TotalSessionsDisplay));
                OnPropertyChanged(nameof(GoalStreakDisplay));
                await LoadAsync();
            });
        };
    }

    public void SetCreateRuleHandler(Func<AutomationRule, Task> handler)
    {
        _createRuleHandler = handler;
    }

    private void SetLoadingDelta(int delta)
    {
        _loadingDepth = Math.Max(0, _loadingDepth + delta);
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsPeriodEmpty));
    }

    private async Task GoTodayAsync()
    {
        _selectedDate = DateTime.Today;
        _processFilter = string.Empty;
        _selectedCategoryFilter = CategoryFilters.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedDate));
        OnPropertyChanged(nameof(ProcessFilter));
        OnPropertyChanged(nameof(SelectedCategoryFilter));
        await RefreshStatsAsync();
    }

    public async Task LoadAsync()
    {
        SetLoadingDelta(1);
        try
        {
            FeedbackMessage = string.Empty;
            var categories = await _categoryRepository.GetAllAsync();
            long? prevId = SelectedCategoryFilter?.Id;
            CategoryFilters.Clear();
            CategoryFilters.Add(new CategoryFilterOption { Id = null, Name = LocalizationManager.Get("Act_AllCategories") });
            foreach (var c in categories)
            {
                CategoryFilters.Add(new CategoryFilterOption { Id = c.Id, Name = c.Name });
            }
            SelectedCategoryFilter = CategoryFilters.FirstOrDefault(x => x.Id == prevId) ?? CategoryFilters.FirstOrDefault();

            await RefreshStatsAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(StatisticsViewModel), "Error cargando estadísticas.", ex);
        }
        finally
        {
            SetLoadingDelta(-1);
        }
    }

    public async Task RefreshStatsAsync()
    {
        SetLoadingDelta(1);
        try
        {
            FeedbackMessage = string.Empty;
            bool excludeIdle = _settingsService.Current.ExcludeIdleFromStatistics;
            long? catId = SelectedCategoryFilter?.Id;
            string? proc = string.IsNullOrWhiteSpace(ProcessFilter) ? null : ProcessFilter.Trim();

            DateTime periodStart;
            DateTime periodEnd;

            if (IsDailyView)
            {
                periodStart = SelectedDate.Date;
                periodEnd = SelectedDate.Date;
                var daily = await _activityRepository.GetDailyStatsAsync(SelectedDate, catId, proc, excludeIdle);
                PeriodTitle = LocalizationManager.Format("Stat_DailyPeriodFormat", SelectedDate);
                TotalActiveSeconds = daily.TotalActiveSeconds;
                TotalIdleSeconds = daily.TotalIdleSeconds;
                TotalSessions = daily.TotalSessions;
                WeeklyTrendText = string.Empty;

                PopulateCollections(daily.TopApplications, daily.CategoryDistribution);
                WeeklyBreakdown.Clear();
            }
            else
            {
                int diffToMonday = ((int)SelectedDate.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
                var weekStart = SelectedDate.Date.AddDays(-diffToMonday);
                periodStart = weekStart;
                periodEnd = weekStart.AddDays(6);

                var weekly = await _activityRepository.GetWeeklyStatsAsync(weekStart, catId, proc, excludeIdle);

                PeriodTitle = LocalizationManager.Format("Stat_WeeklyPeriodFormat", weekly.WeekStartLocal, weekly.WeekEndLocal);
                TotalActiveSeconds = weekly.TotalActiveSeconds;
                TotalIdleSeconds = weekly.TotalIdleSeconds;
                TotalSessions = weekly.DailyBreakdown.Sum(d => d.SessionCount);

                IsTrendPositive = weekly.TrendPercentage >= 0;
                var sign = weekly.TrendPercentage >= 0 ? "+" : string.Empty;
                WeeklyTrendText = LocalizationManager.Format("Stat_WeeklyTrendFormat", sign, weekly.TrendPercentage);

                PopulateCollections(weekly.TopApplications, weekly.CategoryDistribution);

                long maxSeconds = Math.Max(1, weekly.DailyBreakdown.Max(d => d.ActiveSeconds));
                WeeklyBreakdown.Clear();
                foreach (var day in weekly.DailyBreakdown)
                {
                    WeeklyBreakdown.Add(new WeeklyBarPointViewModel
                    {
                        DayLabel = day.DayLabel,
                        DateText = day.DateLocal.ToString("dd/MM"),
                        ActiveSeconds = day.ActiveSeconds,
                        IdleSeconds = day.IdleSeconds,
                        SessionCount = day.SessionCount,
                        BarHeight = Math.Max(4, day.ActiveSeconds * 140.0 / maxSeconds)
                    });
                }
            }

            if (_focusAnalytics is not null)
            {
                var focus = await _focusAnalytics.AnalyzeFocusQualityAsync(periodStart, periodEnd, catId, proc);
                FocusScore = focus.FocusScore;
                DeepBlocksCount = focus.DeepBlocksCount;
                DeepFocusMinutes = focus.DeepFocusMinutes;
                ContextSwitchesCount = focus.ContextSwitchesCount;
                InterruptionsCount = focus.InterruptionsCount;
                AverageRecoveryText = focus.InterruptionsCount > 0
                    ? $"{focus.AverageRecoverySeconds:F0}s / {focus.MedianRecoverySeconds:F0}s"
                    : "0s";
                CurrentGoalStreakDays = focus.CurrentGoalStreakDays;
                BestGoalStreakDays = focus.BestGoalStreakDays;
                FocusTrendPoints = focus.DailyTrend;

                DeepBlocks.Clear();
                foreach (var block in focus.DeepBlocks.Take(12))
                {
                    DeepBlocks.Add(block);
                }

                WeeklyHeatmap = await _focusAnalytics.BuildWeeklyHeatmapAsync(SelectedDate.Date, lookbackDays: 28, catId, proc);

                var generatedInsights = await _focusAnalytics.GenerateInsightsAsync(SelectedDate.Date, lookbackDays: 21);
                Insights.Clear();
                foreach (var insight in generatedInsights)
                {
                    Insights.Add(insight);
                }

                await ComparePeriodsAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(StatisticsViewModel), "Error calculando estadísticas.", ex);
        }
        finally
        {
            SetLoadingDelta(-1);
        }
    }

    public async Task ComparePeriodsAsync()
    {
        if (_focusAnalytics is null) return;

        try
        {
            long? catId = SelectedCategoryFilter?.Id;
            string? proc = string.IsNullOrWhiteSpace(ProcessFilter) ? null : ProcessFilter.Trim();

            var result = await _focusAnalytics.ComparePeriodsAsync(
                ComparePeriodAStart,
                ComparePeriodAEnd,
                ComparePeriodBStart,
                ComparePeriodBEnd,
                catId,
                proc);

            ComparisonResult = result;
            ComparisonCategories.Clear();
            foreach (var delta in result.CategoryDeltas.Take(8))
            {
                long diff = delta.DeltaSeconds;
                string sign = diff >= 0 ? "+" : "-";
                ComparisonCategories.Add(new ComparisonCategoryItem
                {
                    CategoryName = delta.CategoryName,
                    ColorHex = delta.ColorHex,
                    PeriodASeconds = delta.PeriodASeconds,
                    PeriodBSeconds = delta.PeriodBSeconds,
                    DeltaText = $"{sign}{FormatDuration(Math.Abs(diff))}",
                    IsPositiveDelta = diff >= 0
                });
            }

            string pctSign = result.ActiveDeltaPercent >= 0 ? "+" : string.Empty;
            string scoreSign = result.FocusScoreDelta >= 0 ? "+" : string.Empty;
            ComparisonSummaryText = LocalizationManager.Format(
                "Stat_CompareSummaryFormat",
                FormatDuration(result.PeriodAActiveSeconds),
                FormatDuration(result.PeriodBActiveSeconds),
                $"{pctSign}{result.ActiveDeltaPercent:F1}%",
                result.PeriodAFocusScore,
                result.PeriodBFocusScore,
                $"{scoreSign}{result.FocusScoreDelta}",
                result.PeriodADeepMinutes,
                result.PeriodBDeepMinutes,
                result.PeriodAInterruptions,
                result.PeriodBInterruptions);
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(StatisticsViewModel), $"No se pudo comparar períodos: {ex.Message}");
        }
    }

    private async Task ConvertInsightToRuleAsync(UsageInsight? insight)
    {
        if (insight?.SuggestedRuleDraft is null || _createRuleHandler is null)
        {
            return;
        }

        var draft = insight.SuggestedRuleDraft.Clone();
        draft.IsEnabled = false;
        await _createRuleHandler(draft);
    }

    private async Task ExportReadableReportAsync()
    {
        var (periodStart, periodEnd, kind) = ResolveActivePeriodRange();
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = LocalizationManager.Get("Stat_ExportReadableBtn"),
                Filter = "Markdown (*.md)|*.md|HTML (*.html)|*.html|Text (*.txt)|*.txt",
                FileName = $"chronorule-report-{DateTime.Now:yyyyMMdd}"
            };
            if (dialog.ShowDialog() != true) return;

            if (_usageReportService is not null)
            {
                long? catId = SelectedCategoryFilter?.Id;
                string? proc = string.IsNullOrWhiteSpace(ProcessFilter) ? null : ProcessFilter.Trim();
                await _usageReportService.ExportReadableReportAsync(dialog.FileName, periodStart, periodEnd, kind, catId, proc);
            }
            else
            {
                await System.IO.File.WriteAllTextAsync(dialog.FileName, BuildLegacyPlainTextReport());
            }

            FeedbackMessage = LocalizationManager.Format("Stat_ExportSavedFormat", dialog.FileName);
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(StatisticsViewModel), $"No se pudo exportar reporte legible: {ex.Message}");
        }
    }

    private async Task ExportEnhancedCsvAsync()
    {
        if (_usageReportService is null) return;
        var (periodStart, periodEnd, _) = ResolveActivePeriodRange();

        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = LocalizationManager.Get("Stat_ExportEnhancedCsvBtn"),
                Filter = "CSV (*.csv)|*.csv",
                FileName = $"chronorule-focus-{DateTime.Now:yyyyMMdd}.csv"
            };
            if (dialog.ShowDialog() != true) return;

            long? catId = SelectedCategoryFilter?.Id;
            string? proc = string.IsNullOrWhiteSpace(ProcessFilter) ? null : ProcessFilter.Trim();
            await _usageReportService.ExportEnhancedCsvAsync(dialog.FileName, periodStart, periodEnd, catId, proc);
            FeedbackMessage = LocalizationManager.Format("Stat_ExportSavedFormat", dialog.FileName);
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(StatisticsViewModel), $"No se pudo exportar CSV enriquecido: {ex.Message}");
        }
    }

    public async Task CopyReportToClipboardAsync()
    {
        try
        {
            string text;
            if (_usageReportService is not null)
            {
                var (periodStart, periodEnd, kind) = ResolveActivePeriodRange();
                long? catId = SelectedCategoryFilter?.Id;
                string? proc = string.IsNullOrWhiteSpace(ProcessFilter) ? null : ProcessFilter.Trim();
                var doc = await _usageReportService.BuildReportAsync(periodStart, periodEnd, kind, catId, proc);
                text = doc.MarkdownContent;
            }
            else
            {
                text = BuildLegacyPlainTextReport();
            }

            System.Windows.Clipboard.SetText(text);
            FeedbackMessage = LocalizationManager.Get("Stat_ReportCopied");
        }
        catch
        {
        }
    }

    private (DateTime Start, DateTime End, string Kind) ResolveActivePeriodRange()
    {
        if (IsDailyView)
        {
            return (SelectedDate.Date, SelectedDate.Date, "Daily");
        }

        int diffToMonday = ((int)SelectedDate.DayOfWeek - (int)DayOfWeek.Monday + 7) % 7;
        var weekStart = SelectedDate.Date.AddDays(-diffToMonday);
        return (weekStart, weekStart.AddDays(6), "Weekly");
    }

    private void PopulateCollections(IEnumerable<AppUsageStat> apps, IEnumerable<CategoryUsageStat> categories)
    {
        TopApplications.Clear();
        foreach (var app in apps)
        {
            TopApplications.Add(app);
        }

        CategoryDistribution.Clear();
        foreach (var cat in categories)
        {
            CategoryDistribution.Add(cat);
        }
    }

    private string BuildLegacyPlainTextReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"ChronoRule v4 — {PeriodTitle}");
        sb.AppendLine($"{LocalizationManager.Get("Stat_KpiTotalActive")}: {FormatDuration(TotalActiveSeconds)}");
        sb.AppendLine($"{LocalizationManager.Get("Stat_KpiTotalIdle")}: {FormatDuration(TotalIdleSeconds)}");
        sb.AppendLine($"{LocalizationManager.Format("Stat_SessionsBadgeFormat", TotalSessions)}");
        if (!string.IsNullOrWhiteSpace(WeeklyTrendText))
        {
            sb.AppendLine(WeeklyTrendText);
        }

        if (CategoryDistribution.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(LocalizationManager.Get("Stat_CategoryDistTitle") + ":");
            foreach (var c in CategoryDistribution)
            {
                sb.AppendLine($"- {c.CategoryName}: {FormatDuration(c.TotalSeconds)} ({c.Percentage:F1}%)");
            }
        }

        if (TopApplications.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(LocalizationManager.Get("Stat_TimePerAppTitle") + ":");
            foreach (var a in TopApplications.Take(10))
            {
                sb.AppendLine($"- {a.ApplicationName}: {FormatDuration(a.TotalSeconds)} ({a.Percentage:F1}%)");
            }
        }

        return sb.ToString();
    }

    private static string FormatDuration(long totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}h {ts.Minutes:D2}m {ts.Seconds:D2}s"
            : $"{ts.Minutes}m {ts.Seconds:D2}s";
    }
}
