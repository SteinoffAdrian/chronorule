using System.Collections.ObjectModel;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.App.ViewModels;

public enum AppSection
{
    Dashboard,
    Activity,
    Statistics,
    Automations,
    History,
    Settings
}

public sealed class MainViewModel : ObservableObject
{
    private readonly IActivityMonitorService _monitorService;
    private readonly IAutomationEngine _automationEngine;
    private readonly ISettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly IUndoService? _undoService;
    private readonly IContextProfileService? _contextProfileService;
    private Action? _openCommandPaletteHandler;

    private object _currentViewModel;
    private bool _isSyncingProfile;
    private AppSection _currentSection = AppSection.Dashboard;
    private bool _isMonitoringActive;
    private bool _isAutomationActive;
    private bool _isPanicPaused;
    private bool _hasUndoAvailable;
    private string _latestUndoDescription = string.Empty;
    private bool _isGuestMode;
    private bool _isPowerSavingMode;
    private bool _isDarkMode;
    private bool _isCompactSidebar;
    private string _currentForegroundText;
    private string _statusMessage;
    private string _lastWindowKey = "Status_WaitingActivity";
    private string? _lastWindowArg;

    public DashboardViewModel Dashboard { get; }
    public ActivityViewModel Activity { get; }
    public StatisticsViewModel Statistics { get; }
    public AutomationsViewModel Automations { get; }
    public ExecutionHistoryViewModel History { get; }
    public SettingsViewModel Settings { get; }

    public ObservableCollection<ContextProfile> ContextProfiles { get; } = new();
    private ContextProfile? _selectedContextProfile;
    public ContextProfile? SelectedContextProfile
    {
        get => _selectedContextProfile;
        set
        {
            if (SetProperty(ref _selectedContextProfile, value) && !_isSyncingProfile && value is not null)
            {
                _ = SelectContextProfileAsync(value.Id);
            }
        }
    }

    public bool HasContextProfiles => ContextProfiles.Count > 0;

    public object CurrentViewModel
    {
        get => _currentViewModel;
        private set => SetProperty(ref _currentViewModel, value);
    }

    public AppSection CurrentSection
    {
        get => _currentSection;
        private set
        {
            if (SetProperty(ref _currentSection, value))
            {
                OnPropertyChanged(nameof(IsDashboardSelected));
                OnPropertyChanged(nameof(IsActivitySelected));
                OnPropertyChanged(nameof(IsStatisticsSelected));
                OnPropertyChanged(nameof(IsAutomationsSelected));
                OnPropertyChanged(nameof(IsHistorySelected));
                OnPropertyChanged(nameof(IsSettingsSelected));
            }
        }
    }

    public bool IsDashboardSelected => CurrentSection == AppSection.Dashboard;
    public bool IsActivitySelected => CurrentSection == AppSection.Activity;
    public bool IsStatisticsSelected => CurrentSection == AppSection.Statistics;
    public bool IsAutomationsSelected => CurrentSection == AppSection.Automations;
    public bool IsHistorySelected => CurrentSection == AppSection.History;
    public bool IsSettingsSelected => CurrentSection == AppSection.Settings;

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

    public bool IsDarkMode
    {
        get => _isDarkMode;
        private set
        {
            if (SetProperty(ref _isDarkMode, value))
            {
                OnPropertyChanged(nameof(ThemeToggleText));
            }
        }
    }

    public bool IsCompactSidebar
    {
        get => _isCompactSidebar;
        private set
        {
            if (SetProperty(ref _isCompactSidebar, value))
            {
                OnPropertyChanged(nameof(SidebarWidth));
                OnPropertyChanged(nameof(SidebarToggleToolTip));
            }
        }
    }

    public bool IsGuestMode
    {
        get => _isGuestMode;
        private set
        {
            if (SetProperty(ref _isGuestMode, value))
            {
                OnPropertyChanged(nameof(GuestModeText));
            }
        }
    }

    public bool IsPowerSavingMode
    {
        get => _isPowerSavingMode;
        private set
        {
            if (SetProperty(ref _isPowerSavingMode, value))
            {
                OnPropertyChanged(nameof(PowerSavingText));
            }
        }
    }

    public string GuestModeText => IsGuestMode
        ? LocalizationManager.Get("Sidebar_GuestModeOn")
        : LocalizationManager.Get("Sidebar_GuestModeOff");

    public string PowerSavingText => IsPowerSavingMode
        ? LocalizationManager.Get("Sidebar_PowerSavingOn")
        : LocalizationManager.Get("Sidebar_PowerSavingOff");

    public double SidebarWidth => IsCompactSidebar ? 72 : 246;

    public string SidebarToggleToolTip => IsCompactSidebar
        ? LocalizationManager.Get("Sidebar_Expand")
        : LocalizationManager.Get("Sidebar_Collapse");

    public string ThemeToggleText => IsDarkMode
        ? LocalizationManager.Get("Sidebar_ThemeToggleLight")
        : LocalizationManager.Get("Sidebar_ThemeToggleDark");

    public string CurrentForegroundText
    {
        get => _currentForegroundText;
        private set => SetProperty(ref _currentForegroundText, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsPanicPaused
    {
        get => _isPanicPaused;
        private set
        {
            if (SetProperty(ref _isPanicPaused, value))
            {
                OnPropertyChanged(nameof(PanicButtonText));
            }
        }
    }

    public string PanicButtonText => IsPanicPaused
        ? LocalizationManager.Get("Sidebar_PanicResume")
        : LocalizationManager.Get("Sidebar_PanicPause");

    public bool HasUndoAvailable
    {
        get => _hasUndoAvailable;
        private set => SetProperty(ref _hasUndoAvailable, value);
    }

    public string LatestUndoDescription
    {
        get => _latestUndoDescription;
        private set => SetProperty(ref _latestUndoDescription, value);
    }

    public ICommand NavigateCommand { get; }
    public ICommand ToggleMonitoringCommand { get; }
    public ICommand ToggleAutomationCommand { get; }
    public ICommand TogglePanicCommand { get; }
    public ICommand UndoLatestCommand { get; }
    public ICommand ToggleGuestModeCommand { get; }
    public ICommand TogglePowerSavingCommand { get; }
    public ICommand ToggleThemeCommand { get; }
    public ICommand ToggleSidebarCommand { get; }
    public ICommand RefreshActiveCommand { get; }
    public ICommand CycleContextProfileCommand { get; }
    public ICommand OpenCommandPaletteCommand { get; }

    public MainViewModel(
        DashboardViewModel dashboard,
        ActivityViewModel activity,
        StatisticsViewModel statistics,
        AutomationsViewModel automations,
        ExecutionHistoryViewModel history,
        SettingsViewModel settings,
        IActivityMonitorService monitorService,
        IAutomationEngine automationEngine,
        ISettingsService settingsService,
        ThemeService themeService,
        IUndoService? undoService = null,
        IContextProfileService? contextProfileService = null)
    {
        Dashboard = dashboard;
        Activity = activity;
        Statistics = statistics;
        Automations = automations;
        History = history;
        Settings = settings;
        _monitorService = monitorService;
        _automationEngine = automationEngine;
        _settingsService = settingsService;
        _themeService = themeService;
        _undoService = undoService;
        _contextProfileService = contextProfileService;

        _currentViewModel = dashboard;
        _currentForegroundText = LocalizationManager.Get("Status_WaitingActivity");
        _statusMessage = LocalizationManager.Get("Status_SystemReady");
        _isDarkMode = settingsService.Current.ThemeMode == ThemeMode.Dark;
        _isCompactSidebar = settingsService.Current.CompactSidebar;
        _isGuestMode = monitorService.IsGuestMode;
        _isPowerSavingMode = settingsService.Current.PowerSavingMode;
        _isPanicPaused = automationEngine.IsPanicPaused;

        NavigateCommand = new AsyncRelayCommand(p => NavigateAsync(p?.ToString() ?? nameof(AppSection.Dashboard)));
        ToggleMonitoringCommand = new AsyncRelayCommand(ToggleMonitoringAsync);
        ToggleAutomationCommand = new AsyncRelayCommand(ToggleAutomationAsync);
        TogglePanicCommand = new AsyncRelayCommand(TogglePanicAsync);
        UndoLatestCommand = new AsyncRelayCommand(UndoLatestAsync);
        ToggleGuestModeCommand = new AsyncRelayCommand(ToggleGuestModeAsync);
        TogglePowerSavingCommand = new AsyncRelayCommand(TogglePowerSavingAsync);
        ToggleThemeCommand = new AsyncRelayCommand(ToggleThemeAsync);
        ToggleSidebarCommand = new AsyncRelayCommand(ToggleSidebarAsync);
        RefreshActiveCommand = new AsyncRelayCommand(RefreshActiveSectionAsync);
        CycleContextProfileCommand = new AsyncRelayCommand(CycleContextProfileAsync);
        OpenCommandPaletteCommand = new RelayCommand(() => _openCommandPaletteHandler?.Invoke());

        _monitorService.MonitoringStateChanged += (_, running) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => IsMonitoringActive = running);
        _monitorService.GuestModeChanged += (_, guest) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                IsGuestMode = guest;
                if (guest)
                {
                    _lastWindowKey = "Status_GuestModeActive";
                    _lastWindowArg = null;
                    CurrentForegroundText = LocalizationManager.Get(_lastWindowKey);
                }
            });
        _automationEngine.EngineStateChanged += (_, running) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => IsAutomationActive = running);
        _automationEngine.PanicStateChanged += (_, paused) =>
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                IsPanicPaused = paused;
                StatusMessage = LocalizationManager.Get(paused ? "Status_PanicActive" : "Status_PanicResumed");
            });
        if (_undoService is not null)
        {
            _undoService.UndoHistoryChanged += (_, _) =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshUndoState);
        }
        if (_contextProfileService is not null)
        {
            _contextProfileService.ActiveProfileChanged += (_, args) =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
                {
                    await RefreshContextProfilesAsync();
                    StatusMessage = LocalizationManager.Format("Status_ProfileActivatedFormat", args.CurrentProfile.Name);
                });
        }
        _monitorService.ActivityUpdated += (_, args) =>
        {
            string text;
            if (args.IsGuestMode)
            {
                _lastWindowKey = "Status_GuestModeActive";
                _lastWindowArg = null;
                text = LocalizationManager.Get(_lastWindowKey);
            }
            else if (args.IsIdle)
            {
                _lastWindowKey = "Status_UserIdleFormat";
                _lastWindowArg = args.CurrentIdleDuration.ToString(@"mm\:ss");
                text = LocalizationManager.Format(_lastWindowKey, _lastWindowArg);
            }
            else if (args.CurrentWindow is not null)
            {
                _lastWindowKey = string.Empty;
                _lastWindowArg = null;
                text = $"{args.CurrentWindow.ApplicationName} ({args.CurrentWindow.ProcessName})";
            }
            else
            {
                _lastWindowKey = "Status_NoActiveWindow";
                _lastWindowArg = null;
                text = LocalizationManager.Get(_lastWindowKey);
            }

            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => CurrentForegroundText = text);
        };

        _settingsService.SettingsChanged += (_, updated) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                IsDarkMode = updated.ThemeMode == ThemeMode.Dark;
                IsCompactSidebar = updated.CompactSidebar;
                IsGuestMode = updated.IsGuestMode;
                IsPowerSavingMode = updated.PowerSavingMode;
            });
        };

        _themeService.AppearanceChanged += (_, args) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                IsDarkMode = args.Theme == ThemeMode.Dark;
            });
        };

        LocalizationManager.LanguageChanged += (_, _) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                OnPropertyChanged(nameof(ThemeToggleText));
                OnPropertyChanged(nameof(SidebarToggleToolTip));
                OnPropertyChanged(nameof(GuestModeText));
                OnPropertyChanged(nameof(PowerSavingText));
                OnPropertyChanged(nameof(PanicButtonText));
                if (!string.IsNullOrEmpty(_lastWindowKey))
                {
                    CurrentForegroundText = _lastWindowArg is null
                        ? LocalizationManager.Get(_lastWindowKey)
                        : LocalizationManager.Format(_lastWindowKey, _lastWindowArg);
                }
                StatusMessage = LocalizationManager.Get("Status_SystemReady");
            });
        };
    }

    public async Task InitializeAsync()
    {
        IsMonitoringActive = _monitorService.IsRunning;
        IsAutomationActive = _automationEngine.IsRunning;
        IsPanicPaused = _automationEngine.IsPanicPaused;
        IsGuestMode = _monitorService.IsGuestMode;
        IsPowerSavingMode = _settingsService.Current.PowerSavingMode;
        IsDarkMode = _settingsService.Current.ThemeMode == ThemeMode.Dark;
        IsCompactSidebar = _settingsService.Current.CompactSidebar;
        RefreshUndoState();
        await RefreshContextProfilesAsync();
        await Dashboard.LoadAsync();
    }

    public async Task NavigateAsync(string sectionName)
    {
        if (!Enum.TryParse<AppSection>(sectionName, out var section))
        {
            section = AppSection.Dashboard;
        }

        CurrentSection = section;
        await RefreshActiveSectionAsync();
    }

    public async Task RefreshActiveSectionAsync()
    {
        switch (CurrentSection)
        {
            case AppSection.Dashboard:
                CurrentViewModel = Dashboard;
                await Dashboard.LoadAsync();
                break;
            case AppSection.Activity:
                CurrentViewModel = Activity;
                await Activity.LoadAsync();
                break;
            case AppSection.Statistics:
                CurrentViewModel = Statistics;
                await Statistics.LoadAsync();
                break;
            case AppSection.Automations:
                CurrentViewModel = Automations;
                await Automations.LoadAsync();
                break;
            case AppSection.History:
                CurrentViewModel = History;
                await History.LoadAsync();
                break;
            case AppSection.Settings:
                CurrentViewModel = Settings;
                await Settings.LoadAsync();
                break;
        }
    }

    public async Task ToggleMonitoringAsync()
    {
        if (_monitorService.IsRunning)
        {
            await _monitorService.StopAsync();
            StatusMessage = LocalizationManager.Get("Status_MonitoringPaused");
        }
        else
        {
            await _monitorService.StartAsync();
            StatusMessage = LocalizationManager.Get("Status_MonitoringActive");
        }
        IsMonitoringActive = _monitorService.IsRunning;
    }

    public async Task ToggleAutomationAsync()
    {
        if (_automationEngine.IsRunning)
        {
            await _automationEngine.StopAsync();
            StatusMessage = LocalizationManager.Get("Status_RulesPaused");
        }
        else
        {
            await _automationEngine.StartAsync();
            StatusMessage = LocalizationManager.Get("Status_RulesActive");
        }
        IsAutomationActive = _automationEngine.IsRunning;
    }

    public void SetOpenCommandPaletteHandler(Action handler)
    {
        _openCommandPaletteHandler = handler;
    }

    public async Task OpenRuleEditorFromDraftAsync(AutomationRule draft)
    {
        await NavigateAsync(nameof(AppSection.Automations));
        await Automations.OpenRuleEditorWithDraftAsync(draft);
    }

    public async Task ToggleGuestModeAsync()
    {
        bool next = !_monitorService.IsGuestMode;
        await _monitorService.SetGuestModeAsync(next);
        IsGuestMode = _monitorService.IsGuestMode;
        StatusMessage = LocalizationManager.Get(IsGuestMode ? "Status_GuestModeActive" : "Status_MonitoringActive");
    }

    public async Task TogglePowerSavingAsync()
    {
        var updated = _settingsService.Current.Clone();
        updated.PowerSavingMode = !updated.PowerSavingMode;
        updated.DisableVisualEffects = updated.PowerSavingMode;

        _themeService.Apply(updated);
        await _settingsService.SaveAsync(updated);
        IsPowerSavingMode = _settingsService.Current.PowerSavingMode;
        StatusMessage = LocalizationManager.Get(IsPowerSavingMode ? "Status_PowerSavingActive" : "Status_SystemReady");
    }

    public async Task ToggleThemeAsync()
    {
        var updated = _settingsService.Current.Clone();
        var nextTheme = updated.ThemeMode == ThemeMode.Light ? ThemeMode.Dark : ThemeMode.Light;
        updated.ThemeMode = nextTheme;

        _themeService.Apply(updated);
        await _settingsService.SaveAsync(updated);
        IsDarkMode = nextTheme == ThemeMode.Dark;
        StatusMessage = LocalizationManager.Get(nextTheme == ThemeMode.Dark ? "Status_ThemeSwitchedDark" : "Status_ThemeSwitchedLight");
    }

    public async Task ToggleSidebarAsync()
    {
        var updated = _settingsService.Current.Clone();
        updated.CompactSidebar = !updated.CompactSidebar;
        await _settingsService.SaveAsync(updated);
        IsCompactSidebar = _settingsService.Current.CompactSidebar;
    }

    public async Task TogglePanicAsync()
    {
        if (_automationEngine.IsPanicPaused)
        {
            await _automationEngine.ResumeFromPanicAsync();
        }
        else
        {
            await _automationEngine.TriggerPanicPauseAsync();
        }
        IsPanicPaused = _automationEngine.IsPanicPaused;
    }

    public async Task UndoLatestAsync()
    {
        if (_undoService is null)
        {
            return;
        }

        var result = await _undoService.UndoLatestAsync();
        StatusMessage = result.Message;
        RefreshUndoState();
    }

    private void RefreshUndoState()
    {
        if (_undoService is null)
        {
            HasUndoAvailable = false;
            LatestUndoDescription = string.Empty;
            return;
        }

        var items = _undoService.GetAvailableUndoActions();
        HasUndoAvailable = items.Count > 0;
        LatestUndoDescription = items.FirstOrDefault()?.Description ?? string.Empty;
    }

    public async Task RefreshContextProfilesAsync()
    {
        if (_contextProfileService is null) return;

        var list = await _contextProfileService.GetAllAsync();
        _isSyncingProfile = true;
        try
        {
            ContextProfiles.Clear();
            foreach (var p in list.Where(x => x.IsEnabled))
            {
                ContextProfiles.Add(p);
            }
            var activeId = _contextProfileService.ActiveProfile?.Id;
            SelectedContextProfile = ContextProfiles.FirstOrDefault(p => p.Id == activeId)
                ?? ContextProfiles.FirstOrDefault();
            OnPropertyChanged(nameof(HasContextProfiles));
        }
        finally
        {
            _isSyncingProfile = false;
        }
    }

    private async Task SelectContextProfileAsync(Guid profileId)
    {
        if (_contextProfileService is null) return;
        await _contextProfileService.SetActiveProfileAsync(profileId, isAutomatic: false, reason: "Selección manual en barra lateral");
    }

    public async Task CycleContextProfileAsync()
    {
        if (_contextProfileService is null) return;
        await RefreshContextProfilesAsync();
        if (ContextProfiles.Count == 0) return;

        var activeId = _contextProfileService.ActiveProfile?.Id;
        int idx = -1;
        for (int i = 0; i < ContextProfiles.Count; i++)
        {
            if (ContextProfiles[i].Id == activeId)
            {
                idx = i;
                break;
            }
        }
        var next = ContextProfiles[(idx + 1) % ContextProfiles.Count];
        await _contextProfileService.SetActiveProfileAsync(next.Id, isAutomatic: false, reason: "Cambio desde bandeja del sistema");
    }
}
