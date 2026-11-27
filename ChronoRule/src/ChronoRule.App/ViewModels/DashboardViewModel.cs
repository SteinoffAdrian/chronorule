using System.Collections.ObjectModel;
using System.Text;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.App.ViewModels;

public sealed class UpcomingRuleItemViewModel
{
    public Guid RuleId { get; init; }
    public string RuleName { get; init; } = string.Empty;
    public string NextRunText { get; init; } = string.Empty;
    public string CountdownText { get; init; } = string.Empty;
    public string TriggerSummary { get; init; } = string.Empty;
}

public sealed class DashboardCardViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isVisible;
    private int _order;

    public string CardId { get; }
    public DashboardViewModel Dashboard { get; }
    public string Title => LocalizationManager.Get(ResolveTitleKey(CardId));

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (SetProperty(ref _isVisible, value))
            {
                _onChanged();
            }
        }
    }

    public int Order
    {
        get => _order;
        set => SetProperty(ref _order, value);
    }

    public DashboardCardViewModel(string cardId, bool isVisible, int order, DashboardViewModel dashboard, Action onChanged)
    {
        CardId = cardId;
        _isVisible = isVisible;
        _order = order;
        Dashboard = dashboard;
        _onChanged = onChanged;
    }

    public void RefreshTitle() => OnPropertyChanged(nameof(Title));

    private static string ResolveTitleKey(string cardId) => cardId switch
    {
        DashboardCardIds.FocusToday => "Dash_CardFocusToday",
        DashboardCardIds.ActiveMode => "Dash_CardActiveMode",
        DashboardCardIds.UpcomingRules => "Dash_CardUpcomingRules",
        DashboardCardIds.RecentErrors => "Dash_CardRecentErrors",
        DashboardCardIds.AppHealth => "Dash_CardAppHealth",
        DashboardCardIds.Insights => "Dash_CardInsights",
        _ => "Dash_CardFocusToday"
    };
}

public sealed class DashboardViewModel : ObservableObject
{
    private readonly IActivityRepository _activityRepository;
    private readonly IRuleRepository _ruleRepository;
    private readonly IExecutionLogRepository _logRepository;
    private readonly IActivityMonitorService _monitorService;
    private readonly IAutomationEngine _automationEngine;
    private readonly ISettingsService _settingsService;
    private readonly IFocusAnalyticsService? _focusAnalytics;
    private readonly IAppHealthService? _healthService;
    private readonly IContextProfileService? _contextProfileService;

    private Func<AutomationRule, Task>? _createRuleHandler;
    private Action? _openCommandPaletteHandler;
    private bool _isSyncingCards;

    private long _todayActiveSeconds;
    private long _todayIdleSeconds;
    private int _todaySessionCount;
    private int _activeRulesCount;
    private int _totalRulesCount;
    private bool _isMonitoringActive;
    private bool _isAutomationActive;
    private string _activeAppName = LocalizationManager.Get("Dash_NoActivityRecorded");
    private string _activeTabDisplay = string.Empty;
    private string _continuousActivityText = "00:00:00";
    private bool _hasActivitySample;
    private bool _isSampleIdle;
    private double _dailyGoalPercentage;
    private string _dailyGoalText = string.Empty;
    private bool _isDailyGoalReached;
    private string _feedbackMessage = string.Empty;
    private bool _isLoading;
    private bool _hasLoadedOnce;

    // v4 Part 5 Command Center properties
    private bool _isCustomizingCards;
    private int _todayFocusScore;
    private int _todayDeepBlocksCount;
    private int _todayDeepMinutes;
    private int _todayInterruptionsCount;
    private int _currentStreakDays;
    private IReadOnlyList<DailyFocusScorePoint> _sevenDayTrendPoints = Array.Empty<DailyFocusScorePoint>();

    private string _activeProfileName = "—";
    private string _activeProfileColorHex = "#6366F1";
    private string _healthCpuText = "0.0 %";
    private string _healthRamText = "0.0 MB";
    private string _healthDbSizeText = "0.0 MB";
    private string _healthLatencyText = "0.0 ms";
    private string _healthHookModeText = "—";
    private string _healthPowerText = "—";

    public ObservableCollection<AppUsageStat> TopApplications { get; } = new();
    public ObservableCollection<RuleExecutionLog> RecentExecutions { get; } = new();
    public ObservableCollection<DashboardCardViewModel> AllCards { get; } = new();
    public ObservableCollection<DashboardCardViewModel> VisibleCards { get; } = new();
    public ObservableCollection<UpcomingRuleItemViewModel> UpcomingRules { get; } = new();
    public ObservableCollection<string> RecentDashboardErrors { get; } = new();
    public ObservableCollection<UsageInsight> TopInsights { get; } = new();
    public ObservableCollection<ContextProfile> AvailableContextProfiles { get; } = new();

    public long TodayActiveSeconds
    {
        get => _todayActiveSeconds;
        private set => SetProperty(ref _todayActiveSeconds, value);
    }

    public long TodayIdleSeconds
    {
        get => _todayIdleSeconds;
        private set => SetProperty(ref _todayIdleSeconds, value);
    }

    public int TodaySessionCount
    {
        get => _todaySessionCount;
        private set
        {
            if (SetProperty(ref _todaySessionCount, value))
            {
                OnPropertyChanged(nameof(TodaySessionsDisplay));
            }
        }
    }

    public string TodaySessionsDisplay => LocalizationManager.Format("Dash_SessionsCountFormat", TodaySessionCount);

    public int ActiveRulesCount
    {
        get => _activeRulesCount;
        private set => SetProperty(ref _activeRulesCount, value);
    }

    public int TotalRulesCount
    {
        get => _totalRulesCount;
        private set
        {
            if (SetProperty(ref _totalRulesCount, value))
            {
                OnPropertyChanged(nameof(TotalRulesDisplay));
                OnPropertyChanged(nameof(IsDashboardEmptyRules));
            }
        }
    }

    public string TotalRulesDisplay => LocalizationManager.Format("Dash_RulesTotalFormat", TotalRulesCount);

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(ShowInitialSkeleton));
                OnPropertyChanged(nameof(IsDashboardEmptyRules));
            }
        }
    }

    public bool ShowInitialSkeleton => IsLoading && !_hasLoadedOnce;
    public bool IsDashboardEmptyRules => !IsLoading && TotalRulesCount == 0;

    public bool IsMonitoringActive
    {
        get => _isMonitoringActive;
        private set => SetProperty(ref _isMonitoringActive, value);
    }

    public bool IsAutomationActive
    {
        get => _isAutomationActive;
        private set => SetProperty(ref _isAutomationActive, value);
    }

    public string ActiveAppName
    {
        get => _activeAppName;
        private set => SetProperty(ref _activeAppName, value);
    }

    public string ActiveTabDisplay
    {
        get => _activeTabDisplay;
        private set => SetProperty(ref _activeTabDisplay, value);
    }

    public string ContinuousActivityText
    {
        get => _continuousActivityText;
        private set
        {
            if (SetProperty(ref _continuousActivityText, value))
            {
                OnPropertyChanged(nameof(ContinuousActivityDisplay));
            }
        }
    }

    public string ContinuousActivityDisplay => LocalizationManager.Format("Dash_ContinuousFormat", ContinuousActivityText);

    public double DailyGoalPercentage
    {
        get => _dailyGoalPercentage;
        private set => SetProperty(ref _dailyGoalPercentage, value);
    }

    public string DailyGoalText
    {
        get => _dailyGoalText;
        private set => SetProperty(ref _dailyGoalText, value);
    }

    public bool IsDailyGoalReached
    {
        get => _isDailyGoalReached;
        private set => SetProperty(ref _isDailyGoalReached, value);
    }

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        private set => SetProperty(ref _feedbackMessage, value);
    }

    public bool IsCustomizingCards
    {
        get => _isCustomizingCards;
        set => SetProperty(ref _isCustomizingCards, value);
    }

    public int TodayFocusScore
    {
        get => _todayFocusScore;
        private set
        {
            if (SetProperty(ref _todayFocusScore, value))
            {
                OnPropertyChanged(nameof(TodayFocusScoreDisplay));
            }
        }
    }

    public string TodayFocusScoreDisplay => $"{TodayFocusScore}/100";

    public int TodayDeepBlocksCount
    {
        get => _todayDeepBlocksCount;
        private set
        {
            if (SetProperty(ref _todayDeepBlocksCount, value))
            {
                OnPropertyChanged(nameof(TodayDeepFocusDisplay));
            }
        }
    }

    public int TodayDeepMinutes
    {
        get => _todayDeepMinutes;
        private set
        {
            if (SetProperty(ref _todayDeepMinutes, value))
            {
                OnPropertyChanged(nameof(TodayDeepFocusDisplay));
            }
        }
    }

    public string TodayDeepFocusDisplay => $"{TodayDeepBlocksCount} ({TodayDeepMinutes}m)";

    public int TodayInterruptionsCount
    {
        get => _todayInterruptionsCount;
        private set => SetProperty(ref _todayInterruptionsCount, value);
    }

    public int CurrentStreakDays
    {
        get => _currentStreakDays;
        private set
        {
            if (SetProperty(ref _currentStreakDays, value))
            {
                OnPropertyChanged(nameof(TodayStreakDisplay));
            }
        }
    }

    public string TodayStreakDisplay => $"{CurrentStreakDays}d";

    public IReadOnlyList<DailyFocusScorePoint> SevenDayTrendPoints
    {
        get => _sevenDayTrendPoints;
        private set => SetProperty(ref _sevenDayTrendPoints, value);
    }

    public string ActiveProfileName
    {
        get => _activeProfileName;
        private set => SetProperty(ref _activeProfileName, value);
    }

    public string ActiveProfileColorHex
    {
        get => _activeProfileColorHex;
        private set => SetProperty(ref _activeProfileColorHex, value);
    }

    public string HealthCpuText
    {
        get => _healthCpuText;
        private set => SetProperty(ref _healthCpuText, value);
    }

    public string HealthRamText
    {
        get => _healthRamText;
        private set => SetProperty(ref _healthRamText, value);
    }

    public string HealthDbSizeText
    {
        get => _healthDbSizeText;
        private set => SetProperty(ref _healthDbSizeText, value);
    }

    public string HealthLatencyText
    {
        get => _healthLatencyText;
        private set => SetProperty(ref _healthLatencyText, value);
    }

    public string HealthHookModeText
    {
        get => _healthHookModeText;
        private set => SetProperty(ref _healthHookModeText, value);
    }

    public string HealthPowerText
    {
        get => _healthPowerText;
        private set => SetProperty(ref _healthPowerText, value);
    }

    public ICommand RefreshCommand { get; }
    public ICommand CopySummaryCommand { get; }
    public ICommand OpenCommandPaletteCommand { get; }
    public ICommand ToggleCustomizeCardsCommand { get; }
    public ICommand MoveCardUpCommand { get; }
    public ICommand MoveCardDownCommand { get; }
    public ICommand ResetCardLayoutCommand { get; }
    public ICommand ActivateContextProfileCommand { get; }
    public ICommand RunUpcomingRuleCommand { get; }
    public ICommand ConvertInsightToRuleCommand { get; }
    public ICommand CreateFirstRuleCommand { get; }

    public DashboardViewModel(
        IActivityRepository activityRepository,
        IRuleRepository ruleRepository,
        IExecutionLogRepository logRepository,
        IActivityMonitorService monitorService,
        IAutomationEngine automationEngine,
        ISettingsService settingsService,
        IFocusAnalyticsService? focusAnalytics = null,
        IAppHealthService? healthService = null,
        IContextProfileService? contextProfileService = null)
    {
        _activityRepository = activityRepository;
        _ruleRepository = ruleRepository;
        _logRepository = logRepository;
        _monitorService = monitorService;
        _automationEngine = automationEngine;
        _settingsService = settingsService;
        _focusAnalytics = focusAnalytics;
        _healthService = healthService;
        _contextProfileService = contextProfileService;

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        CopySummaryCommand = new RelayCommand(CopySummaryToClipboard);
        OpenCommandPaletteCommand = new RelayCommand(() => _openCommandPaletteHandler?.Invoke());
        ToggleCustomizeCardsCommand = new RelayCommand(() => IsCustomizingCards = !IsCustomizingCards);
        MoveCardUpCommand = new RelayCommand(p => MoveCard(p as DashboardCardViewModel, -1));
        MoveCardDownCommand = new RelayCommand(p => MoveCard(p as DashboardCardViewModel, 1));
        ResetCardLayoutCommand = new RelayCommand(ResetCardLayout);
        ActivateContextProfileCommand = new AsyncRelayCommand(p => ActivateProfileAsync(p as ContextProfile));
        RunUpcomingRuleCommand = new AsyncRelayCommand(p => RunUpcomingRuleAsync(p as UpcomingRuleItemViewModel));
        ConvertInsightToRuleCommand = new AsyncRelayCommand(p => ConvertInsightToRuleAsync(p as UsageInsight));
        CreateFirstRuleCommand = new AsyncRelayCommand(CreateFirstRuleAsync);

        SyncCardsFromSettings();

        _monitorService.MonitoringStateChanged += (_, running) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => IsMonitoringActive = running);
        _automationEngine.EngineStateChanged += (_, running) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => IsAutomationActive = running);
        _monitorService.ActivityUpdated += (_, args) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                _hasActivitySample = true;
                _isSampleIdle = args.IsIdle;
                ActiveAppName = args.IsIdle
                    ? LocalizationManager.Get("Dash_IdleUser")
                    : args.CurrentWindow?.ApplicationName ?? LocalizationManager.Get("Common_None");
                ActiveTabDisplay = args.IsIdle || args.CurrentWindow is null
                    ? string.Empty
                    : (!string.IsNullOrWhiteSpace(args.CurrentWindow.TabIdentifier)
                        ? args.CurrentWindow.TabIdentifier
                        : args.CurrentWindow.WindowTitle);
                ContinuousActivityText = args.ContinuousActivityDuration.ToString(@"hh\:mm\:ss");
            });
        };
        _automationEngine.RuleExecuted += (_, log) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                RecentExecutions.Insert(0, log);
                while (RecentExecutions.Count > 10)
                {
                    RecentExecutions.RemoveAt(RecentExecutions.Count - 1);
                }

                if (log.Status is ExecutionStatus.Failed or ExecutionStatus.Blocked or ExecutionStatus.Warning)
                {
                    RecentDashboardErrors.Insert(0, $"[{log.ExecutedAtLocal:HH:mm}] {log.RuleName}: {log.Message}");
                    while (RecentDashboardErrors.Count > 8)
                    {
                        RecentDashboardErrors.RemoveAt(RecentDashboardErrors.Count - 1);
                    }
                }
            });
        };

        if (_contextProfileService is not null)
        {
            _contextProfileService.ActiveProfileChanged += (_, args) =>
            {
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    ActiveProfileName = args.CurrentProfile?.Name ?? "—";
                    ActiveProfileColorHex = args.CurrentProfile?.ColorHex ?? "#6366F1";
                });
            };
        }

        _settingsService.SettingsChanged += (_, _) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                UpdateDailyGoalMetrics();
                if (!_isSyncingCards)
                {
                    SyncCardsFromSettings();
                }
            });

        LocalizationManager.LanguageChanged += (_, _) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (!_hasActivitySample)
                {
                    ActiveAppName = LocalizationManager.Get("Dash_NoActivityRecorded");
                }
                else if (_isSampleIdle)
                {
                    ActiveAppName = LocalizationManager.Get("Dash_IdleUser");
                }

                foreach (var card in AllCards)
                {
                    card.RefreshTitle();
                }

                OnPropertyChanged(nameof(TodaySessionsDisplay));
                OnPropertyChanged(nameof(ContinuousActivityDisplay));
                OnPropertyChanged(nameof(TotalRulesDisplay));
                UpdateDailyGoalMetrics();
                FeedbackMessage = string.Empty;
            });
    }

    public void SetCreateRuleHandler(Func<AutomationRule, Task> handler)
    {
        _createRuleHandler = handler;
    }

    public void SetOpenCommandPaletteHandler(Action handler)
    {
        _openCommandPaletteHandler = handler;
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            FeedbackMessage = string.Empty;
            IsMonitoringActive = _monitorService.IsRunning;
            IsAutomationActive = _automationEngine.IsRunning;

            var daily = await _activityRepository.GetDailyStatsAsync(
                DateTime.Today,
                excludeIdle: _settingsService.Current.ExcludeIdleFromStatistics);

            TodayActiveSeconds = daily.TotalActiveSeconds;
            TodayIdleSeconds = daily.TotalIdleSeconds;
            TodaySessionCount = daily.TotalSessions;
            UpdateDailyGoalMetrics();

            TopApplications.Clear();
            foreach (var app in daily.TopApplications.Take(6))
            {
                TopApplications.Add(app);
            }

            var rules = await _ruleRepository.GetAllAsync();
            TotalRulesCount = rules.Count;
            ActiveRulesCount = rules.Count(r => r.IsEnabled);

            BuildUpcomingRules(rules);

            var logs = await _logRepository.QueryAsync(limit: 15);
            RecentExecutions.Clear();
            foreach (var log in logs.Take(10))
            {
                RecentExecutions.Add(log);
            }

            await RefreshCommandCenterCardsAsync(logs);
            _hasLoadedOnce = true;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(ShowInitialSkeleton));
            OnPropertyChanged(nameof(IsDashboardEmptyRules));
        }
    }

    private void BuildUpcomingRules(IReadOnlyList<AutomationRule> rules)
    {
        var nowLocal = DateTime.Now;
        var upcoming = rules
            .Where(r => r.IsEnabled && r.Trigger.Type == TriggerType.Schedule)
            .Select(r => new
            {
                Rule = r,
                NextUtc = ScheduleHelper.CalculateNextExecutionUtc(r.Trigger, nowLocal) ?? r.NextScheduledExecutionUtc
            })
            .Where(x => x.NextUtc.HasValue)
            .OrderBy(x => x.NextUtc!.Value)
            .Take(5)
            .ToList();

        UpcomingRules.Clear();
        foreach (var item in upcoming)
        {
            var nextLocal = item.NextUtc!.Value.ToLocalTime();
            var diff = nextLocal - nowLocal;
            string countdown = diff.TotalMinutes < 1
                ? "<1m"
                : diff.TotalHours >= 24
                    ? $"{(int)diff.TotalDays}d {diff.Hours}h"
                    : diff.TotalHours >= 1
                        ? $"{(int)diff.TotalHours}h {diff.Minutes:D2}m"
                        : $"{Math.Max(1, (int)Math.Ceiling(diff.TotalMinutes))}m";

            UpcomingRules.Add(new UpcomingRuleItemViewModel
            {
                RuleId = item.Rule.Id,
                RuleName = item.Rule.Name,
                NextRunText = nextLocal.ToString("dd/MM HH:mm"),
                CountdownText = countdown,
                TriggerSummary = item.Rule.Trigger.Summary
            });
        }
    }

    private async Task RefreshCommandCenterCardsAsync(IReadOnlyList<RuleExecutionLog> recentLogs)
    {
        if (_contextProfileService is not null)
        {
            var active = _contextProfileService.ActiveProfile;
            ActiveProfileName = active?.Name ?? "—";
            ActiveProfileColorHex = active?.ColorHex ?? "#6366F1";

            var allProfiles = await _contextProfileService.GetAllAsync();
            AvailableContextProfiles.Clear();
            foreach (var p in allProfiles.Where(x => x.IsEnabled))
            {
                AvailableContextProfiles.Add(p);
            }
        }

        RecentDashboardErrors.Clear();
        foreach (var log in recentLogs.Where(l => l.Status is ExecutionStatus.Failed or ExecutionStatus.Blocked or ExecutionStatus.Warning).Take(4))
        {
            RecentDashboardErrors.Add($"[{log.ExecutedAtLocal:HH:mm}] {log.RuleName}: {log.Message}");
        }

        if (_healthService is not null)
        {
            try
            {
                var h = await _healthService.CaptureSnapshotAsync();
                HealthCpuText = $"{h.CpuUsagePercent:F1} %";
                HealthRamText = $"{h.WorkingSetMb:F0} MB";
                HealthDbSizeText = $"{(h.DatabaseSizeBytes / (1024.0 * 1024.0)):F2} MB";
                HealthLatencyText = $"{h.LastMonitorLatencyMs:F1} ms";
                HealthHookModeText = LocalizationManager.Get(h.EventHookActive ? "Set_HealthHookActive" : "Set_HealthHookFallback");
                var batPct = h.BatteryPercent >= 0 ? $" ({h.BatteryPercent}%)" : string.Empty;
                HealthPowerText = LocalizationManager.Get(h.IsOnBattery ? "Set_HealthPowerBattery" : "Set_HealthPowerAC") + batPct;

                foreach (var err in h.RecentErrors.Take(4))
                {
                    RecentDashboardErrors.Add(err);
                }
            }
            catch
            {
            }
        }

        if (_focusAnalytics is not null)
        {
            try
            {
                var focus = await _focusAnalytics.AnalyzeFocusQualityAsync(DateTime.Today, DateTime.Today);
                TodayFocusScore = focus.FocusScore;
                TodayDeepBlocksCount = focus.DeepBlocksCount;
                TodayDeepMinutes = focus.DeepFocusMinutes;
                TodayInterruptionsCount = focus.InterruptionsCount;
                CurrentStreakDays = focus.CurrentGoalStreakDays;
                SevenDayTrendPoints = focus.DailyTrend;

                var insights = await _focusAnalytics.GenerateInsightsAsync(DateTime.Today, lookbackDays: 21);
                TopInsights.Clear();
                foreach (var ins in insights.Take(3))
                {
                    TopInsights.Add(ins);
                }
            }
            catch
            {
            }
        }
    }

    private void SyncCardsFromSettings()
    {
        _isSyncingCards = true;
        try
        {
            var configured = _settingsService.Current.DashboardCards;
            if (configured is null || configured.Count == 0)
            {
                configured = AppSettings.CreateDefaultDashboardCards();
            }

            var ordered = configured
                .OrderBy(c => c.Order)
                .ToList();

            AllCards.Clear();
            VisibleCards.Clear();
            int idx = 0;
            foreach (var cfg in ordered)
            {
                var vm = new DashboardCardViewModel(cfg.CardId, cfg.IsVisible, idx++, this, OnCardConfigEdited);
                AllCards.Add(vm);
                if (vm.IsVisible)
                {
                    VisibleCards.Add(vm);
                }
            }
        }
        finally
        {
            _isSyncingCards = false;
        }
    }

    private void OnCardConfigEdited()
    {
        if (_isSyncingCards) return;
        RebuildVisibleCards();
        _ = PersistCardLayoutAsync();
    }

    private void RebuildVisibleCards()
    {
        VisibleCards.Clear();
        int order = 0;
        foreach (var card in AllCards)
        {
            card.Order = order++;
            if (card.IsVisible)
            {
                VisibleCards.Add(card);
            }
        }
    }

    private void MoveCard(DashboardCardViewModel? card, int delta)
    {
        if (card is null) return;
        int idx = AllCards.IndexOf(card);
        if (idx < 0) return;

        int targetIdx = idx + delta;
        if (targetIdx < 0 || targetIdx >= AllCards.Count) return;

        AllCards.Move(idx, targetIdx);
        RebuildVisibleCards();
        _ = PersistCardLayoutAsync();
    }

    private void ResetCardLayout()
    {
        _isSyncingCards = true;
        try
        {
            var defaults = AppSettings.CreateDefaultDashboardCards();
            AllCards.Clear();
            VisibleCards.Clear();
            foreach (var cfg in defaults)
            {
                var vm = new DashboardCardViewModel(cfg.CardId, cfg.IsVisible, cfg.Order, this, OnCardConfigEdited);
                AllCards.Add(vm);
                VisibleCards.Add(vm);
            }
        }
        finally
        {
            _isSyncingCards = false;
        }

        _ = PersistCardLayoutAsync();
    }

    private async Task PersistCardLayoutAsync()
    {
        _isSyncingCards = true;
        try
        {
            var updated = _settingsService.Current.Clone();
            updated.DashboardCards = AllCards
                .Select((c, i) => new DashboardCardConfig
                {
                    CardId = c.CardId,
                    IsVisible = c.IsVisible,
                    Order = i
                })
                .ToList();
            await _settingsService.SaveAsync(updated);
        }
        finally
        {
            _isSyncingCards = false;
        }
    }

    private async Task ActivateProfileAsync(ContextProfile? profile)
    {
        if (_contextProfileService is null || profile is null) return;
        await _contextProfileService.SetActiveProfileAsync(profile.Id, isAutomatic: false, reason: "Cambio rápido desde Centro de mando");
        FeedbackMessage = LocalizationManager.Format("Status_ProfileActivatedFormat", profile.Name);
    }

    private async Task RunUpcomingRuleAsync(UpcomingRuleItemViewModel? item)
    {
        if (item is null) return;
        var log = await _automationEngine.ExecuteRuleManuallyAsync(item.RuleId);
        FeedbackMessage = $"{item.RuleName}: {log.Message}";
        await LoadAsync();
    }

    private async Task ConvertInsightToRuleAsync(UsageInsight? insight)
    {
        if (insight?.SuggestedRuleDraft is null || _createRuleHandler is null) return;
        var draft = insight.SuggestedRuleDraft.Clone();
        draft.IsEnabled = false;
        await _createRuleHandler(draft);
    }

    private async Task CreateFirstRuleAsync()
    {
        if (_createRuleHandler is null) return;
        var draft = new AutomationRule
        {
            Name = LocalizationManager.Get("Auto_NewRuleDefaultName"),
            IsEnabled = true,
            CooldownSeconds = 30
        };
        await _createRuleHandler(draft);
    }

    private void UpdateDailyGoalMetrics()
    {
        int goalMinutes = Math.Max(15, _settingsService.Current.DailyFocusGoalMinutes);
        long goalSeconds = goalMinutes * 60L;
        double pct = Math.Min(100.0, Math.Round(TodayActiveSeconds * 100.0 / goalSeconds, 0));

        DailyGoalPercentage = pct;
        IsDailyGoalReached = TodayActiveSeconds >= goalSeconds;

        var activeFormatted = FormatShortDuration(TodayActiveSeconds);
        var goalFormatted = FormatShortDuration(goalSeconds);
        DailyGoalText = IsDailyGoalReached
            ? $"{LocalizationManager.Get("Dash_GoalCompleted")} ({activeFormatted} / {goalFormatted})"
            : LocalizationManager.Format("Dash_GoalProgressFormat", activeFormatted, goalFormatted, pct);
    }

    private void CopySummaryToClipboard()
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"ChronoRule v4 — {DateTime.Today:dd/MM/yyyy}");
            sb.AppendLine($"{LocalizationManager.Get("Stat_FocusScoreLabel")}: {TodayFocusScoreDisplay} · {LocalizationManager.Get("Stat_DeepBlocksLabel")}: {TodayDeepFocusDisplay}");
            sb.AppendLine($"{LocalizationManager.Get("Dash_KpiActiveToday")}: {FormatShortDuration(TodayActiveSeconds)}");
            sb.AppendLine($"{LocalizationManager.Get("Dash_KpiIdleToday")}: {FormatShortDuration(TodayIdleSeconds)}");
            sb.AppendLine($"{LocalizationManager.Get("Dash_GoalTitle")}: {DailyGoalText}");

            if (TopApplications.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(LocalizationManager.Get("Dash_TopAppsTitle") + ":");
                foreach (var app in TopApplications.Take(5))
                {
                    sb.AppendLine($"- {app.ApplicationName}: {FormatShortDuration(app.TotalSeconds)} ({app.Percentage:F1}%)");
                }
            }

            System.Windows.Clipboard.SetText(sb.ToString());
            FeedbackMessage = LocalizationManager.Get("Dash_SummaryCopied");
        }
        catch
        {
        }
    }

    private static string FormatShortDuration(long totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        if (ts.TotalHours >= 1)
        {
            return $"{(int)ts.TotalHours}h {ts.Minutes:D2}m";
        }
        return $"{ts.Minutes}m";
    }
}
