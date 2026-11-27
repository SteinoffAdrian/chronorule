using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed class CategoryFocusWeightItem : ObservableObject
{
    private double _weight = 1.0;

    public string CategoryName { get; init; } = string.Empty;

    public double Weight
    {
        get => _weight;
        set => SetProperty(ref _weight, Math.Clamp(Math.Round(value, 2), 0.0, 2.0));
    }
}

public sealed class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IDataPortabilityService _portabilityService;
    private readonly IAutomationEngine _automationEngine;
    private readonly ThemeService _themeService;
    private readonly IAppLogger _logger;
    private readonly IAppHealthService? _healthService;
    private readonly IBackupService? _backupService;
    private readonly IActivityMonitorService? _monitorService;
    private readonly IActivityRepository? _activityRepository;
    private readonly IVariableService? _variableService;
    private readonly GlobalHotkeyService? _hotkeyService;
    private readonly IContextProfileService? _contextProfileService;
    private readonly IPluginService? _pluginService;
    private readonly ILocalApiServerService? _localApiService;
    private readonly IUsageReportService? _usageReportService;
    private readonly Action? _openOnboardingHandler;

    private bool _isLoading;

    private AppLanguage _selectedLanguage = AppLanguage.SpanishArgentina;
    private ThemeMode _selectedThemeMode = ThemeMode.Dark;
    private StyleProfile _selectedStyleProfile = StyleProfile.ModernVibrant;
    private AccentPreset _selectedAccentPreset = AccentPreset.ProfileDefault;
    private string _customAccentHex = "#6366F1";
    private UiDensity _selectedUiDensity = UiDensity.Normal;
    private CornerStyle _selectedCornerStyle = CornerStyle.Balanced;
    private BorderContrastMode _selectedBorderContrast = BorderContrastMode.Defined;
    private FontScaleMode _selectedFontScale = FontScaleMode.Normal;
    private bool _compactSidebar;

    // v4 Performance & Power Saving
    private bool _powerSavingMode;
    private bool _disableVisualEffects;
    private bool _respectSystemReducedMotion = true;
    private bool _useEventDrivenMonitoring = true;
    private int _autoArchiveDays = 90;
    private bool _autoCompactDatabase = true;

    private int _dailyFocusGoalMinutes = 240;
    private bool _enableBreakReminder;
    private int _breakReminderMinutes = 50;
    private bool _confirmBeforeExit;

    private int _monitoringIntervalMs;
    private int _idleThresholdSeconds;
    private bool _excludeIdleFromStatistics;
    private bool _recordIdleSeparately;
    private bool _captureWindowTitles;

    // v4 Privacy
    private bool _countOnlyMode;
    private bool _encryptWindowTitles;
    private string _privacyTitleExclusionRules = string.Empty;
    private bool _isGuestMode;

    // v4 Backups & Two-PC Folder Sync
    private bool _autoBackupEnabled = true;
    private int _autoBackupIntervalHours = 24;
    private int _maxBackupRetentionCount = 10;
    private bool _includeHistoryInBackup = true;
    private string _backupPassphrase = string.Empty;
    private bool _autoSyncEnabled;
    private string _syncFolderPath = string.Empty;

    private bool _startWithWindows;
    private bool _minimizeToTray;
    private bool _enableNotifications;
    private bool _allowCustomCommands;
    private bool _confirmDestructiveActions;
    private int _defaultRuleCooldownSeconds;
    private int _maxAutomationRecursionDepth;
    private string _storageDirectory = string.Empty;
    private string _logDirectory = string.Empty;

    // v4 Part 2: Quiet Hours, Global Limits, Panic Hotkey, Undo & Variables
    private bool _quietHoursEnabled;
    private string _quietHoursStart = "22:00";
    private string _quietHoursEnd = "07:00";
    private int _maxNotificationsPerHour = 30;
    private int _maxRuleExecutionsPerMinute = 20;
    private bool _panicHotkeyEnabled = true;
    private string _panicHotkeyModifiers = "Ctrl+Alt+Shift";
    private string _panicHotkeyKey = "P";
    private bool _undoEnabled = true;
    private int _undoWindowMinutes = 15;

    // v4 Part 3: Context Profiles & Integration Settings
    private bool _autoSwitchContextProfiles = true;
    private bool _focusAssistEnabled;
    private string _defaultWebhookUrl = string.Empty;
    private string _calendarOutputFolder = string.Empty;
    private string _smtpHost = string.Empty;
    private int _smtpPort = 587;
    private bool _smtpUseSsl = true;
    private string _smtpUsername = string.Empty;
    private string _smtpFromEmail = string.Empty;

    private Guid? _editingProfileId;
    private string _profileName = string.Empty;
    private string _profileDescription = string.Empty;
    private string _profileColorHex = "#6366F1";
    private bool _profileSuppressNotifications;
    private WindowLayoutPreset _profileWindowLayout = WindowLayoutPreset.CenterFocus;
    private string _profileAutoWifiSsids = string.Empty;
    private string _profileAutoProcessNames = string.Empty;
    private bool _profileAutoOnlyOnBattery;
    private bool _profileAutoRequiresExternalMonitor;
    private bool _profileAutoCameraOrMicActive;
    private string _profileAutoTimeStart = string.Empty;
    private string _profileAutoTimeEnd = string.Empty;
    private string _activeContextProfileName = "—";

    private VariableScope _newVarScope = VariableScope.Global;
    private string _newVarKey = string.Empty;
    private VariableDataType _newVarDataType = VariableDataType.Text;
    private string _newVarValue = string.Empty;

    private string _newCategoryName = string.Empty;
    private string _newCategoryColor = "#4F46E5";
    private string _statusMessage = string.Empty;

    // Health telemetry display
    private string _healthCpuText = "0.0 %";
    private string _healthRamText = "0.0 MB";
    private string _healthDbSizeText = "0.0 MB";
    private string _healthLatencyText = "0.0 ms";
    private string _healthHookModeText = "—";
    private string _healthPowerText = "—";
    private string _healthSessionsCountText = "0 / 0";

    // Backup preview display
    private bool _hasBackupPreview;
    private string _pendingRestoreFilePath = string.Empty;
    private string _previewSummaryText = string.Empty;
    private string _previewWarningsText = string.Empty;

    // v4 Part 4: Plugins, Local API/CLI & Optional External AI Assistant
    private bool _localApiEnabled;
    private int _localApiPort = 47831;
    private string _localApiToken = string.Empty;
    private int _dryRunDefaultDays = 14;
    private bool _enableExternalAiRuleAssistant;
    private AiAssistantProvider _aiAssistantProvider = AiAssistantProvider.OpenAiCompatible;
    private string _aiEndpointUrl = "https://api.openai.com/v1/chat/completions";
    private string _aiModelName = "gpt-4o-mini";
    private string _aiApiKeyInput = string.Empty;
    private bool _hasSavedAiApiKey;

    // v4 Part 5: Focus Quality Weights, Scheduled Reports & Global Hotkeys
    private int _deepFocusThresholdMinutes = 25;
    private bool _autoDailyReportEnabled;
    private string _autoDailyReportTime = "19:30";
    private bool _autoWeeklyReportEnabled;
    private DayOfWeek _autoWeeklyReportDay = DayOfWeek.Friday;
    private bool _autoReportShowNotification = true;
    private bool _autoReportSendWebhook;
    private bool _autoReportSendEmail;
    private string _autoReportRecipientEmail = string.Empty;
    private bool _commandPaletteHotkeyEnabled = true;
    private string _commandPaletteHotkeyModifiers = "Ctrl+Alt";
    private string _commandPaletteHotkeyKey = "K";
    private bool _guestModeHotkeyEnabled = true;
    private string _guestModeHotkeyModifiers = "Ctrl+Alt+Shift";
    private string _guestModeHotkeyKey = "G";
    private bool _cycleProfileHotkeyEnabled = true;
    private string _cycleProfileHotkeyModifiers = "Ctrl+Alt+Shift";
    private string _cycleProfileHotkeyKey = "M";
    private bool _toggleAutomationHotkeyEnabled = true;
    private string _toggleAutomationHotkeyModifiers = "Ctrl+Alt+Shift";
    private string _toggleAutomationHotkeyKey = "R";
    private string _hotkeyRegistrationStatusText = string.Empty;

    public ObservableCollection<Category> Categories { get; } = new();
    public ObservableCollection<CategoryFocusWeightItem> CategoryFocusWeights { get; } = new();
    public ObservableCollection<AutomationVariable> Variables { get; } = new();
    public ObservableCollection<ContextProfile> ContextProfiles { get; } = new();
    public ObservableCollection<PluginStateRecord> Plugins { get; } = new();
    public ObservableCollection<string> RecentErrors { get; } = new();
    public ObservableCollection<string> PreviewRuleNames { get; } = new();
    public ObservableCollection<LocalizedOption<AppLanguage>> Languages { get; } = new();
    public ObservableCollection<LocalizedOption<ThemeMode>> ThemeModes { get; } = new();
    public ObservableCollection<LocalizedOption<StyleProfile>> StyleProfiles { get; } = new();
    public ObservableCollection<LocalizedOption<AccentPreset>> AccentPresets { get; } = new();
    public ObservableCollection<LocalizedOption<UiDensity>> UiDensities { get; } = new();
    public ObservableCollection<LocalizedOption<CornerStyle>> CornerStyles { get; } = new();
    public ObservableCollection<LocalizedOption<BorderContrastMode>> BorderContrasts { get; } = new();
    public ObservableCollection<LocalizedOption<FontScaleMode>> FontScales { get; } = new();
    public ObservableCollection<LocalizedOption<VariableScope>> VariableScopes { get; } = new();
    public ObservableCollection<LocalizedOption<VariableDataType>> VariableDataTypes { get; } = new();
    public ObservableCollection<LocalizedOption<WindowLayoutPreset>> WindowLayoutPresets { get; } = new();
    public ObservableCollection<LocalizedOption<AiAssistantProvider>> AiProviders { get; } = new();
    public ObservableCollection<LocalizedOption<DayOfWeek>> WeeklyReportDays { get; } = new();

    public event EventHandler? ContextProfilesUpdated;

    public IReadOnlyList<string> QuickAccentHexSwatches { get; } = new[]
    {
        "#6366F1", "#06B6D4", "#10B981", "#F43F5E", "#F59E0B", "#A855F7", "#38BDF8", "#F4F4F5"
    };

    public LocalizedOption<AppLanguage>? SelectedLanguageOption
    {
        get => Languages.FirstOrDefault(x => x.Value == _selectedLanguage);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedLanguage != value.Value)
            {
                _selectedLanguage = value.Value;
                OnPropertyChanged();
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public LocalizedOption<ThemeMode>? SelectedThemeModeOption
    {
        get => ThemeModes.FirstOrDefault(x => x.Value == _selectedThemeMode);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedThemeMode != value.Value)
            {
                _selectedThemeMode = value.Value;
                OnPropertyChanged();
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public LocalizedOption<StyleProfile>? SelectedStyleProfileOption
    {
        get => StyleProfiles.FirstOrDefault(x => x.Value == _selectedStyleProfile);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedStyleProfile != value.Value)
            {
                _selectedStyleProfile = value.Value;
                OnPropertyChanged();
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public LocalizedOption<AccentPreset>? SelectedAccentPresetOption
    {
        get => AccentPresets.FirstOrDefault(x => x.Value == _selectedAccentPreset);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedAccentPreset != value.Value)
            {
                _selectedAccentPreset = value.Value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsCustomAccentSelected));
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public bool IsCustomAccentSelected => _selectedAccentPreset == AccentPreset.Custom;

    public string CustomAccentHex
    {
        get => _customAccentHex;
        set
        {
            if (SetProperty(ref _customAccentHex, value) && !_isLoading && ContrastHelper.TryParseHexColor(value, out _))
            {
                if (_selectedAccentPreset != AccentPreset.Custom)
                {
                    _selectedAccentPreset = AccentPreset.Custom;
                    OnPropertyChanged(nameof(SelectedAccentPresetOption));
                    OnPropertyChanged(nameof(IsCustomAccentSelected));
                }
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public LocalizedOption<UiDensity>? SelectedUiDensityOption
    {
        get => UiDensities.FirstOrDefault(x => x.Value == _selectedUiDensity);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedUiDensity != value.Value)
            {
                _selectedUiDensity = value.Value;
                OnPropertyChanged();
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public LocalizedOption<CornerStyle>? SelectedCornerStyleOption
    {
        get => CornerStyles.FirstOrDefault(x => x.Value == _selectedCornerStyle);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedCornerStyle != value.Value)
            {
                _selectedCornerStyle = value.Value;
                OnPropertyChanged();
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public LocalizedOption<BorderContrastMode>? SelectedBorderContrastOption
    {
        get => BorderContrasts.FirstOrDefault(x => x.Value == _selectedBorderContrast);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedBorderContrast != value.Value)
            {
                _selectedBorderContrast = value.Value;
                OnPropertyChanged();
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public LocalizedOption<FontScaleMode>? SelectedFontScaleOption
    {
        get => FontScales.FirstOrDefault(x => x.Value == _selectedFontScale);
        set
        {
            if (value is null || _isLoading) return;
            if (_selectedFontScale != value.Value)
            {
                _selectedFontScale = value.Value;
                OnPropertyChanged();
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public bool CompactSidebar
    {
        get => _compactSidebar;
        set
        {
            if (SetProperty(ref _compactSidebar, value) && !_isLoading)
            {
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public bool PowerSavingMode
    {
        get => _powerSavingMode;
        set
        {
            if (SetProperty(ref _powerSavingMode, value) && !_isLoading)
            {
                if (value)
                {
                    _disableVisualEffects = true;
                    OnPropertyChanged(nameof(DisableVisualEffects));
                }
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public bool DisableVisualEffects
    {
        get => _disableVisualEffects;
        set
        {
            if (SetProperty(ref _disableVisualEffects, value) && !_isLoading)
            {
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public bool RespectSystemReducedMotion
    {
        get => _respectSystemReducedMotion;
        set
        {
            if (SetProperty(ref _respectSystemReducedMotion, value) && !_isLoading)
            {
                _ = PersistAppearancePreviewAsync();
            }
        }
    }

    public bool UseEventDrivenMonitoring { get => _useEventDrivenMonitoring; set => SetProperty(ref _useEventDrivenMonitoring, value); }
    public int AutoArchiveDays { get => _autoArchiveDays; set => SetProperty(ref _autoArchiveDays, value); }
    public bool AutoCompactDatabase { get => _autoCompactDatabase; set => SetProperty(ref _autoCompactDatabase, value); }

    public int DailyFocusGoalMinutes { get => _dailyFocusGoalMinutes; set => SetProperty(ref _dailyFocusGoalMinutes, value); }
    public bool EnableBreakReminder { get => _enableBreakReminder; set => SetProperty(ref _enableBreakReminder, value); }
    public int BreakReminderMinutes { get => _breakReminderMinutes; set => SetProperty(ref _breakReminderMinutes, value); }
    public bool ConfirmBeforeExit { get => _confirmBeforeExit; set => SetProperty(ref _confirmBeforeExit, value); }

    public int MonitoringIntervalMs { get => _monitoringIntervalMs; set => SetProperty(ref _monitoringIntervalMs, value); }
    public int IdleThresholdSeconds { get => _idleThresholdSeconds; set => SetProperty(ref _idleThresholdSeconds, value); }
    public bool ExcludeIdleFromStatistics { get => _excludeIdleFromStatistics; set => SetProperty(ref _excludeIdleFromStatistics, value); }
    public bool RecordIdleSeparately { get => _recordIdleSeparately; set => SetProperty(ref _recordIdleSeparately, value); }
    public bool CaptureWindowTitles { get => _captureWindowTitles; set => SetProperty(ref _captureWindowTitles, value); }

    public bool CountOnlyMode { get => _countOnlyMode; set => SetProperty(ref _countOnlyMode, value); }
    public bool EncryptWindowTitles { get => _encryptWindowTitles; set => SetProperty(ref _encryptWindowTitles, value); }
    public string PrivacyTitleExclusionRules { get => _privacyTitleExclusionRules; set => SetProperty(ref _privacyTitleExclusionRules, value); }

    public bool IsGuestMode
    {
        get => _isGuestMode;
        set
        {
            if (SetProperty(ref _isGuestMode, value) && !_isLoading && _monitorService is not null)
            {
                _ = _monitorService.SetGuestModeAsync(value);
            }
        }
    }

    public bool AutoBackupEnabled { get => _autoBackupEnabled; set => SetProperty(ref _autoBackupEnabled, value); }
    public int AutoBackupIntervalHours { get => _autoBackupIntervalHours; set => SetProperty(ref _autoBackupIntervalHours, value); }
    public int MaxBackupRetentionCount { get => _maxBackupRetentionCount; set => SetProperty(ref _maxBackupRetentionCount, value); }
    public bool IncludeHistoryInBackup { get => _includeHistoryInBackup; set => SetProperty(ref _includeHistoryInBackup, value); }
    public string BackupPassphrase { get => _backupPassphrase; set => SetProperty(ref _backupPassphrase, value); }
    public bool AutoSyncEnabled { get => _autoSyncEnabled; set => SetProperty(ref _autoSyncEnabled, value); }
    public string SyncFolderPath { get => _syncFolderPath; set => SetProperty(ref _syncFolderPath, value); }

    public bool StartWithWindows { get => _startWithWindows; set => SetProperty(ref _startWithWindows, value); }
    public bool MinimizeToTray { get => _minimizeToTray; set => SetProperty(ref _minimizeToTray, value); }
    public bool EnableNotifications { get => _enableNotifications; set => SetProperty(ref _enableNotifications, value); }
    public bool AllowCustomCommands { get => _allowCustomCommands; set => SetProperty(ref _allowCustomCommands, value); }
    public bool ConfirmDestructiveActions { get => _confirmDestructiveActions; set => SetProperty(ref _confirmDestructiveActions, value); }
    public int DefaultRuleCooldownSeconds { get => _defaultRuleCooldownSeconds; set => SetProperty(ref _defaultRuleCooldownSeconds, value); }
    public int MaxAutomationRecursionDepth { get => _maxAutomationRecursionDepth; set => SetProperty(ref _maxAutomationRecursionDepth, value); }
    public string StorageDirectory { get => _storageDirectory; private set => SetProperty(ref _storageDirectory, value); }
    public string LogDirectory { get => _logDirectory; private set => SetProperty(ref _logDirectory, value); }

    public bool QuietHoursEnabled { get => _quietHoursEnabled; set => SetProperty(ref _quietHoursEnabled, value); }
    public string QuietHoursStart { get => _quietHoursStart; set => SetProperty(ref _quietHoursStart, value); }
    public string QuietHoursEnd { get => _quietHoursEnd; set => SetProperty(ref _quietHoursEnd, value); }
    public int MaxNotificationsPerHour { get => _maxNotificationsPerHour; set => SetProperty(ref _maxNotificationsPerHour, value); }
    public int MaxRuleExecutionsPerMinute { get => _maxRuleExecutionsPerMinute; set => SetProperty(ref _maxRuleExecutionsPerMinute, value); }
    public bool PanicHotkeyEnabled { get => _panicHotkeyEnabled; set => SetProperty(ref _panicHotkeyEnabled, value); }
    public string PanicHotkeyModifiers { get => _panicHotkeyModifiers; set => SetProperty(ref _panicHotkeyModifiers, value); }
    public string PanicHotkeyKey { get => _panicHotkeyKey; set => SetProperty(ref _panicHotkeyKey, value); }
    public bool UndoEnabled { get => _undoEnabled; set => SetProperty(ref _undoEnabled, value); }
    public int UndoWindowMinutes { get => _undoWindowMinutes; set => SetProperty(ref _undoWindowMinutes, value); }

    public bool AutoSwitchContextProfiles { get => _autoSwitchContextProfiles; set => SetProperty(ref _autoSwitchContextProfiles, value); }
    public bool FocusAssistEnabled { get => _focusAssistEnabled; set => SetProperty(ref _focusAssistEnabled, value); }
    public string DefaultWebhookUrl { get => _defaultWebhookUrl; set => SetProperty(ref _defaultWebhookUrl, value); }
    public string CalendarOutputFolder { get => _calendarOutputFolder; set => SetProperty(ref _calendarOutputFolder, value); }
    public string SmtpHost { get => _smtpHost; set => SetProperty(ref _smtpHost, value); }
    public int SmtpPort { get => _smtpPort; set => SetProperty(ref _smtpPort, value); }
    public bool SmtpUseSsl { get => _smtpUseSsl; set => SetProperty(ref _smtpUseSsl, value); }
    public string SmtpUsername { get => _smtpUsername; set => SetProperty(ref _smtpUsername, value); }
    public string SmtpFromEmail { get => _smtpFromEmail; set => SetProperty(ref _smtpFromEmail, value); }

    public bool HasContextProfileService => _contextProfileService is not null;
    public string ActiveContextProfileName { get => _activeContextProfileName; private set => SetProperty(ref _activeContextProfileName, value); }
    public string ProfileName { get => _profileName; set => SetProperty(ref _profileName, value); }
    public string ProfileDescription { get => _profileDescription; set => SetProperty(ref _profileDescription, value); }
    public string ProfileColorHex { get => _profileColorHex; set => SetProperty(ref _profileColorHex, value); }
    public bool ProfileSuppressNotifications { get => _profileSuppressNotifications; set => SetProperty(ref _profileSuppressNotifications, value); }
    public WindowLayoutPreset ProfileWindowLayout
    {
        get => _profileWindowLayout;
        set { if (SetProperty(ref _profileWindowLayout, value)) OnPropertyChanged(nameof(SelectedProfileWindowLayoutOption)); }
    }
    public LocalizedOption<WindowLayoutPreset>? SelectedProfileWindowLayoutOption
    {
        get => WindowLayoutPresets.FirstOrDefault(x => x.Value == _profileWindowLayout);
        set { if (value is not null) ProfileWindowLayout = value.Value; }
    }
    public string ProfileAutoWifiSsids { get => _profileAutoWifiSsids; set => SetProperty(ref _profileAutoWifiSsids, value); }
    public string ProfileAutoProcessNames { get => _profileAutoProcessNames; set => SetProperty(ref _profileAutoProcessNames, value); }
    public bool ProfileAutoOnlyOnBattery { get => _profileAutoOnlyOnBattery; set => SetProperty(ref _profileAutoOnlyOnBattery, value); }
    public bool ProfileAutoRequiresExternalMonitor { get => _profileAutoRequiresExternalMonitor; set => SetProperty(ref _profileAutoRequiresExternalMonitor, value); }
    public bool ProfileAutoCameraOrMicActive { get => _profileAutoCameraOrMicActive; set => SetProperty(ref _profileAutoCameraOrMicActive, value); }
    public string ProfileAutoTimeStart { get => _profileAutoTimeStart; set => SetProperty(ref _profileAutoTimeStart, value); }
    public string ProfileAutoTimeEnd { get => _profileAutoTimeEnd; set => SetProperty(ref _profileAutoTimeEnd, value); }

    public VariableScope NewVarScope
    {
        get => _newVarScope;
        set { if (SetProperty(ref _newVarScope, value)) OnPropertyChanged(nameof(SelectedVarScopeOption)); }
    }
    public LocalizedOption<VariableScope>? SelectedVarScopeOption
    {
        get => VariableScopes.FirstOrDefault(x => x.Value == _newVarScope);
        set { if (value is not null) NewVarScope = value.Value; }
    }
    public string NewVarKey { get => _newVarKey; set => SetProperty(ref _newVarKey, value); }
    public VariableDataType NewVarDataType
    {
        get => _newVarDataType;
        set { if (SetProperty(ref _newVarDataType, value)) OnPropertyChanged(nameof(SelectedVarDataTypeOption)); }
    }
    public LocalizedOption<VariableDataType>? SelectedVarDataTypeOption
    {
        get => VariableDataTypes.FirstOrDefault(x => x.Value == _newVarDataType);
        set { if (value is not null) NewVarDataType = value.Value; }
    }
    public string NewVarValue { get => _newVarValue; set => SetProperty(ref _newVarValue, value); }
    public bool HasVariableService => _variableService is not null;

    public string NewCategoryName { get => _newCategoryName; set => SetProperty(ref _newCategoryName, value); }
    public string NewCategoryColor { get => _newCategoryColor; set => SetProperty(ref _newCategoryColor, value); }
    public string StatusMessage { get => _statusMessage; private set => SetProperty(ref _statusMessage, value); }

    // Health Properties
    public string HealthCpuText { get => _healthCpuText; private set => SetProperty(ref _healthCpuText, value); }
    public string HealthRamText { get => _healthRamText; private set => SetProperty(ref _healthRamText, value); }
    public string HealthDbSizeText { get => _healthDbSizeText; private set => SetProperty(ref _healthDbSizeText, value); }
    public string HealthLatencyText { get => _healthLatencyText; private set => SetProperty(ref _healthLatencyText, value); }
    public string HealthHookModeText { get => _healthHookModeText; private set => SetProperty(ref _healthHookModeText, value); }
    public string HealthPowerText { get => _healthPowerText; private set => SetProperty(ref _healthPowerText, value); }
    public string HealthSessionsCountText { get => _healthSessionsCountText; private set => SetProperty(ref _healthSessionsCountText, value); }
    public bool HasRecentErrors => RecentErrors.Count > 0;

    // Backup Preview Properties
    public bool HasBackupPreview { get => _hasBackupPreview; private set => SetProperty(ref _hasBackupPreview, value); }
    public string PreviewSummaryText { get => _previewSummaryText; private set => SetProperty(ref _previewSummaryText, value); }
    public string PreviewWarningsText { get => _previewWarningsText; private set => SetProperty(ref _previewWarningsText, value); }

    public ICommand SaveSettingsCommand { get; }
    public ICommand ResetDefaultsCommand { get; }
    public ICommand SelectQuickAccentCommand { get; }
    public ICommand AddCategoryCommand { get; }
    public ICommand DeleteCategoryCommand { get; }
    public ICommand ExportJsonCommand { get; }
    public ICommand ImportJsonCommand { get; }
    public ICommand ExportCsvCommand { get; }
    public ICommand OpenStorageFolderCommand { get; }
    public ICommand OpenLogsFolderCommand { get; }

    // v4 Part 1 Commands
    public ICommand RefreshHealthCommand { get; }
    public ICommand CompactDatabaseCommand { get; }
    public ICommand ArchiveHistoryCommand { get; }
    public ICommand CleanLogsCommand { get; }
    public ICommand ScrubSavedTitlesCommand { get; }
    public ICommand CreateBackupCommand { get; }
    public ICommand PreviewBackupForRestoreCommand { get; }
    public ICommand ConfirmRestoreBackupCommand { get; }
    public ICommand CancelBackupPreviewCommand { get; }
    public ICommand BrowseSyncFolderCommand { get; }
    public ICommand SyncNowCommand { get; }

    // v4 Part 2 Commands
    public ICommand SaveVariableCommand { get; }
    public ICommand DeleteVariableCommand { get; }
    public ICommand ResetDailyVariablesCommand { get; }

    // v4 Part 4 Properties
    public bool HasPluginService => _pluginService is not null;
    public bool HasPlugins => Plugins.Count > 0;
    public string PluginsDirectory => _pluginService?.PluginsDirectory ?? string.Empty;

    public bool LocalApiEnabled { get => _localApiEnabled; set => SetProperty(ref _localApiEnabled, value); }
    public int LocalApiPort { get => _localApiPort; set => SetProperty(ref _localApiPort, value); }
    public string LocalApiToken { get => _localApiToken; set => SetProperty(ref _localApiToken, value); }
    public string LocalApiStatusText => _localApiService is not null && _localApiService.IsListening
        ? LocalizationManager.Format("Set_ApiListeningFormat", _localApiService.ActivePort)
        : LocalizationManager.Get("Set_ApiStopped");
    public int DryRunDefaultDays { get => _dryRunDefaultDays; set => SetProperty(ref _dryRunDefaultDays, value); }
    public bool EnableExternalAiRuleAssistant { get => _enableExternalAiRuleAssistant; set => SetProperty(ref _enableExternalAiRuleAssistant, value); }
    public AiAssistantProvider AiAssistantProvider
    {
        get => _aiAssistantProvider;
        set { if (SetProperty(ref _aiAssistantProvider, value)) OnPropertyChanged(nameof(SelectedAiProviderOption)); }
    }
    public LocalizedOption<AiAssistantProvider>? SelectedAiProviderOption
    {
        get => AiProviders.FirstOrDefault(x => x.Value == _aiAssistantProvider);
        set { if (value is not null) AiAssistantProvider = value.Value; }
    }
    public string AiEndpointUrl { get => _aiEndpointUrl; set => SetProperty(ref _aiEndpointUrl, value); }
    public string AiModelName { get => _aiModelName; set => SetProperty(ref _aiModelName, value); }
    public string AiApiKeyInput { get => _aiApiKeyInput; set => SetProperty(ref _aiApiKeyInput, value); }
    public bool HasSavedAiApiKey
    {
        get => _hasSavedAiApiKey;
        private set
        {
            if (SetProperty(ref _hasSavedAiApiKey, value))
            {
                OnPropertyChanged(nameof(AiKeyStatusText));
            }
        }
    }
    public string AiKeyStatusText => HasSavedAiApiKey
        ? LocalizationManager.Get("Set_AiKeySaved")
        : LocalizationManager.Get("Set_AiKeyEmpty");

    // v4 Part 3 Commands
    public ICommand ActivateProfileCommand { get; }
    public ICommand EditProfileCommand { get; }
    public ICommand NewProfileDraftCommand { get; }
    public ICommand SaveProfileCommand { get; }
    public ICommand DeleteProfileCommand { get; }
    public ICommand BrowseCalendarFolderCommand { get; }

    // v4 Part 4 Commands
    public ICommand ReloadPluginsCommand { get; }
    public ICommand ApprovePluginCommand { get; }
    public ICommand RejectPluginCommand { get; }
    public ICommand RevokePluginCommand { get; }
    public ICommand OpenPluginsFolderCommand { get; }
    public ICommand CreateSamplePluginCommand { get; }
    public ICommand RegenerateApiTokenCommand { get; }
    public ICommand CopyApiTokenCommand { get; }
    public ICommand ClearAiApiKeyCommand { get; }

    // v4 Part 5 Properties & Commands
    public bool HasUsageReportService => _usageReportService is not null;
    public int DeepFocusThresholdMinutes { get => _deepFocusThresholdMinutes; set => SetProperty(ref _deepFocusThresholdMinutes, value); }
    public bool AutoDailyReportEnabled { get => _autoDailyReportEnabled; set => SetProperty(ref _autoDailyReportEnabled, value); }
    public string AutoDailyReportTime { get => _autoDailyReportTime; set => SetProperty(ref _autoDailyReportTime, value); }
    public bool AutoWeeklyReportEnabled { get => _autoWeeklyReportEnabled; set => SetProperty(ref _autoWeeklyReportEnabled, value); }
    public DayOfWeek AutoWeeklyReportDay
    {
        get => _autoWeeklyReportDay;
        set { if (SetProperty(ref _autoWeeklyReportDay, value)) OnPropertyChanged(nameof(SelectedWeeklyReportDayOption)); }
    }
    public LocalizedOption<DayOfWeek>? SelectedWeeklyReportDayOption
    {
        get => WeeklyReportDays.FirstOrDefault(x => x.Value == _autoWeeklyReportDay);
        set { if (value is not null) AutoWeeklyReportDay = value.Value; }
    }
    public bool AutoReportShowNotification { get => _autoReportShowNotification; set => SetProperty(ref _autoReportShowNotification, value); }
    public bool AutoReportSendWebhook { get => _autoReportSendWebhook; set => SetProperty(ref _autoReportSendWebhook, value); }
    public bool AutoReportSendEmail { get => _autoReportSendEmail; set => SetProperty(ref _autoReportSendEmail, value); }
    public string AutoReportRecipientEmail { get => _autoReportRecipientEmail; set => SetProperty(ref _autoReportRecipientEmail, value); }

    public bool CommandPaletteHotkeyEnabled { get => _commandPaletteHotkeyEnabled; set => SetProperty(ref _commandPaletteHotkeyEnabled, value); }
    public string CommandPaletteHotkeyModifiers { get => _commandPaletteHotkeyModifiers; set => SetProperty(ref _commandPaletteHotkeyModifiers, value); }
    public string CommandPaletteHotkeyKey { get => _commandPaletteHotkeyKey; set => SetProperty(ref _commandPaletteHotkeyKey, value); }
    public bool GuestModeHotkeyEnabled { get => _guestModeHotkeyEnabled; set => SetProperty(ref _guestModeHotkeyEnabled, value); }
    public string GuestModeHotkeyModifiers { get => _guestModeHotkeyModifiers; set => SetProperty(ref _guestModeHotkeyModifiers, value); }
    public string GuestModeHotkeyKey { get => _guestModeHotkeyKey; set => SetProperty(ref _guestModeHotkeyKey, value); }
    public bool CycleProfileHotkeyEnabled { get => _cycleProfileHotkeyEnabled; set => SetProperty(ref _cycleProfileHotkeyEnabled, value); }
    public string CycleProfileHotkeyModifiers { get => _cycleProfileHotkeyModifiers; set => SetProperty(ref _cycleProfileHotkeyModifiers, value); }
    public string CycleProfileHotkeyKey { get => _cycleProfileHotkeyKey; set => SetProperty(ref _cycleProfileHotkeyKey, value); }
    public bool ToggleAutomationHotkeyEnabled { get => _toggleAutomationHotkeyEnabled; set => SetProperty(ref _toggleAutomationHotkeyEnabled, value); }
    public string ToggleAutomationHotkeyModifiers { get => _toggleAutomationHotkeyModifiers; set => SetProperty(ref _toggleAutomationHotkeyModifiers, value); }
    public string ToggleAutomationHotkeyKey { get => _toggleAutomationHotkeyKey; set => SetProperty(ref _toggleAutomationHotkeyKey, value); }
    public string HotkeyRegistrationStatusText { get => _hotkeyRegistrationStatusText; private set => SetProperty(ref _hotkeyRegistrationStatusText, value); }

    public ICommand SendReportNowCommand { get; }
    public ICommand ReopenOnboardingCommand { get; }

    public SettingsViewModel(
        ISettingsService settingsService,
        ICategoryRepository categoryRepository,
        IDataPortabilityService portabilityService,
        IAutomationEngine automationEngine,
        ThemeService themeService,
        IAppLogger logger,
        IAppHealthService? healthService = null,
        IBackupService? backupService = null,
        IActivityMonitorService? monitorService = null,
        IActivityRepository? activityRepository = null,
        IVariableService? variableService = null,
        GlobalHotkeyService? hotkeyService = null,
        IContextProfileService? contextProfileService = null,
        IPluginService? pluginService = null,
        ILocalApiServerService? localApiService = null,
        IUsageReportService? usageReportService = null,
        Action? openOnboardingHandler = null)
    {
        _settingsService = settingsService;
        _categoryRepository = categoryRepository;
        _portabilityService = portabilityService;
        _automationEngine = automationEngine;
        _themeService = themeService;
        _logger = logger;
        _healthService = healthService;
        _backupService = backupService;
        _monitorService = monitorService;
        _activityRepository = activityRepository;
        _variableService = variableService;
        _hotkeyService = hotkeyService;
        _contextProfileService = contextProfileService;
        _pluginService = pluginService;
        _localApiService = localApiService;
        _usageReportService = usageReportService;
        _openOnboardingHandler = openOnboardingHandler;

        RebuildLocalizedOptions();

        SaveSettingsCommand = new AsyncRelayCommand(SaveSettingsAsync);
        ResetDefaultsCommand = new AsyncRelayCommand(ResetDefaultsAsync);
        ReopenOnboardingCommand = new RelayCommand(() => _openOnboardingHandler?.Invoke());
        SelectQuickAccentCommand = new RelayCommand(p =>
        {
            if (p is string hex && ContrastHelper.TryParseHexColor(hex, out _))
            {
                CustomAccentHex = hex;
            }
        });
        AddCategoryCommand = new AsyncRelayCommand(AddCategoryAsync);
        DeleteCategoryCommand = new AsyncRelayCommand(p => DeleteCategoryAsync(p as Category));
        ExportJsonCommand = new AsyncRelayCommand(ExportJsonAsync);
        ImportJsonCommand = new AsyncRelayCommand(ImportJsonAsync);
        ExportCsvCommand = new AsyncRelayCommand(ExportCsvAsync);
        OpenStorageFolderCommand = new RelayCommand(() => OpenFolder(StorageDirectory));
        OpenLogsFolderCommand = new RelayCommand(() => OpenFolder(LogDirectory));

        RefreshHealthCommand = new AsyncRelayCommand(RefreshHealthAsync);
        CompactDatabaseCommand = new AsyncRelayCommand(CompactDatabaseAsync);
        ArchiveHistoryCommand = new AsyncRelayCommand(ArchiveHistoryAsync);
        CleanLogsCommand = new AsyncRelayCommand(CleanLogsAsync);
        ScrubSavedTitlesCommand = new AsyncRelayCommand(ScrubSavedTitlesAsync);
        CreateBackupCommand = new AsyncRelayCommand(CreateBackupAsync);
        PreviewBackupForRestoreCommand = new AsyncRelayCommand(PreviewBackupForRestoreAsync);
        ConfirmRestoreBackupCommand = new AsyncRelayCommand(ConfirmRestoreBackupAsync);
        CancelBackupPreviewCommand = new RelayCommand(ClearBackupPreview);
        BrowseSyncFolderCommand = new RelayCommand(BrowseSyncFolder);
        SyncNowCommand = new AsyncRelayCommand(SyncNowAsync);

        SaveVariableCommand = new AsyncRelayCommand(SaveVariableAsync);
        DeleteVariableCommand = new AsyncRelayCommand(p => DeleteVariableAsync(p as AutomationVariable));
        ResetDailyVariablesCommand = new AsyncRelayCommand(ResetDailyVariablesAsync);

        ActivateProfileCommand = new AsyncRelayCommand(p => ActivateProfileAsync(p as ContextProfile));
        EditProfileCommand = new RelayCommand(p => LoadProfileDraft(p as ContextProfile));
        NewProfileDraftCommand = new RelayCommand(ResetProfileDraft);
        SaveProfileCommand = new AsyncRelayCommand(SaveProfileAsync);
        DeleteProfileCommand = new AsyncRelayCommand(p => DeleteProfileAsync(p as ContextProfile));
        BrowseCalendarFolderCommand = new RelayCommand(BrowseCalendarFolder);

        ReloadPluginsCommand = new AsyncRelayCommand(ReloadPluginsAsync);
        ApprovePluginCommand = new AsyncRelayCommand(p => ApprovePluginAsync(p as PluginStateRecord));
        RejectPluginCommand = new AsyncRelayCommand(p => RejectPluginAsync(p as PluginStateRecord, revoke: false));
        RevokePluginCommand = new AsyncRelayCommand(p => RejectPluginAsync(p as PluginStateRecord, revoke: true));
        OpenPluginsFolderCommand = new RelayCommand(() =>
        {
            if (!string.IsNullOrWhiteSpace(PluginsDirectory))
            {
                Directory.CreateDirectory(PluginsDirectory);
                OpenFolder(PluginsDirectory);
            }
        });
        CreateSamplePluginCommand = new AsyncRelayCommand(CreateSamplePluginAsync);
        RegenerateApiTokenCommand = new RelayCommand(RegenerateApiToken);
        CopyApiTokenCommand = new RelayCommand(CopyApiToken);
        ClearAiApiKeyCommand = new RelayCommand(ClearAiApiKey);
        SendReportNowCommand = new AsyncRelayCommand(SendReportNowAsync);

        if (_contextProfileService is not null)
        {
            _contextProfileService.ActiveProfileChanged += (_, _) =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () => await LoadContextProfilesAsync());
        }

        if (_variableService is not null)
        {
            _variableService.VariablesChanged += (_, _) =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () => await LoadVariablesAsync());
        }

        _settingsService.SettingsChanged += (_, updated) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                if (_isLoading) return;
                _isLoading = true;
                try
                {
                    SyncAppearanceFrom(updated);
                }
                finally
                {
                    _isLoading = false;
                }
            });
        };

        LocalizationManager.LanguageChanged += (_, _) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                RebuildLocalizedOptions();
                _ = RefreshHealthAsync();
            });
        };
    }

    private void SyncAppearanceFrom(AppSettings s)
    {
        _selectedLanguage = s.Language;
        _selectedThemeMode = s.ThemeMode;
        _selectedStyleProfile = s.StyleProfile;
        _selectedAccentPreset = s.AccentPreset;
        _customAccentHex = s.CustomAccentHex;
        _selectedUiDensity = s.UiDensity;
        _selectedCornerStyle = s.CornerStyle;
        _selectedBorderContrast = s.BorderContrast;
        _selectedFontScale = s.FontScale;
        _compactSidebar = s.CompactSidebar;
        _powerSavingMode = s.PowerSavingMode;
        _disableVisualEffects = s.DisableVisualEffects;
        _respectSystemReducedMotion = s.RespectSystemReducedMotion;
        _isGuestMode = s.IsGuestMode;

        OnPropertyChanged(nameof(SelectedLanguageOption));
        OnPropertyChanged(nameof(SelectedThemeModeOption));
        OnPropertyChanged(nameof(SelectedStyleProfileOption));
        OnPropertyChanged(nameof(SelectedAccentPresetOption));
        OnPropertyChanged(nameof(IsCustomAccentSelected));
        OnPropertyChanged(nameof(CustomAccentHex));
        OnPropertyChanged(nameof(SelectedUiDensityOption));
        OnPropertyChanged(nameof(SelectedCornerStyleOption));
        OnPropertyChanged(nameof(SelectedBorderContrastOption));
        OnPropertyChanged(nameof(SelectedFontScaleOption));
        OnPropertyChanged(nameof(CompactSidebar));
        OnPropertyChanged(nameof(PowerSavingMode));
        OnPropertyChanged(nameof(DisableVisualEffects));
        OnPropertyChanged(nameof(RespectSystemReducedMotion));
        OnPropertyChanged(nameof(IsGuestMode));
    }

    private void RebuildLocalizedOptions()
    {
        bool prevLoading = _isLoading;
        _isLoading = true;
        try
        {
            RebuildList(Languages);
            RebuildList(ThemeModes);
            RebuildList(StyleProfiles);
            RebuildList(AccentPresets);
            RebuildList(UiDensities);
            RebuildList(CornerStyles);
            RebuildList(BorderContrasts);
            RebuildList(FontScales);
            RebuildList(VariableScopes);
            RebuildList(VariableDataTypes);
            RebuildList(WindowLayoutPresets);
            RebuildList(AiProviders);

            WeeklyReportDays.Clear();
            foreach (var dow in Enum.GetValues<DayOfWeek>())
            {
                WeeklyReportDays.Add(new LocalizedOption<DayOfWeek>(dow, LocalizationManager.GetShortDay(dow)));
            }

            OnPropertyChanged(nameof(SelectedLanguageOption));
            OnPropertyChanged(nameof(SelectedThemeModeOption));
            OnPropertyChanged(nameof(SelectedStyleProfileOption));
            OnPropertyChanged(nameof(SelectedAccentPresetOption));
            OnPropertyChanged(nameof(SelectedUiDensityOption));
            OnPropertyChanged(nameof(SelectedCornerStyleOption));
            OnPropertyChanged(nameof(SelectedBorderContrastOption));
            OnPropertyChanged(nameof(SelectedFontScaleOption));
            OnPropertyChanged(nameof(SelectedVarScopeOption));
            OnPropertyChanged(nameof(SelectedVarDataTypeOption));
            OnPropertyChanged(nameof(SelectedProfileWindowLayoutOption));
            OnPropertyChanged(nameof(SelectedAiProviderOption));
            OnPropertyChanged(nameof(SelectedWeeklyReportDayOption));
            OnPropertyChanged(nameof(LocalApiStatusText));
            OnPropertyChanged(nameof(AiKeyStatusText));
        }
        finally
        {
            _isLoading = prevLoading;
        }
    }

    private static void RebuildList<TEnum>(ObservableCollection<LocalizedOption<TEnum>> target) where TEnum : struct, Enum
    {
        target.Clear();
        foreach (var item in Enum.GetValues<TEnum>())
        {
            target.Add(new LocalizedOption<TEnum>(item, LocalizationManager.GetEnumLabel(item)));
        }
    }

    public async Task LoadAsync()
    {
        _isLoading = true;
        try
        {
            var current = _settingsService.Current;
            SyncAppearanceFrom(current);

            UseEventDrivenMonitoring = current.UseEventDrivenMonitoring;
            AutoArchiveDays = current.AutoArchiveDays;
            AutoCompactDatabase = current.AutoCompactDatabase;

            DailyFocusGoalMinutes = current.DailyFocusGoalMinutes;
            EnableBreakReminder = current.EnableBreakReminder;
            BreakReminderMinutes = current.BreakReminderMinutes;
            ConfirmBeforeExit = current.ConfirmBeforeExit;

            MonitoringIntervalMs = current.MonitoringIntervalMs;
            IdleThresholdSeconds = current.IdleThresholdSeconds;
            ExcludeIdleFromStatistics = current.ExcludeIdleFromStatistics;
            RecordIdleSeparately = current.RecordIdleSeparately;
            CaptureWindowTitles = current.CaptureWindowTitles;

            CountOnlyMode = current.CountOnlyMode;
            EncryptWindowTitles = current.EncryptWindowTitles;
            PrivacyTitleExclusionRules = current.PrivacyTitleExclusionRules;
            IsGuestMode = current.IsGuestMode;

            AutoBackupEnabled = current.AutoBackupEnabled;
            AutoBackupIntervalHours = current.AutoBackupIntervalHours;
            MaxBackupRetentionCount = current.MaxBackupRetentionCount;
            IncludeHistoryInBackup = current.IncludeHistoryInBackup;
            AutoSyncEnabled = current.AutoSyncEnabled;
            SyncFolderPath = current.SyncFolderPath;

            StartWithWindows = current.StartWithWindows;
            MinimizeToTray = current.MinimizeToTray;
            EnableNotifications = current.EnableNotifications;
            AllowCustomCommands = current.AllowCustomCommands;
            ConfirmDestructiveActions = current.ConfirmDestructiveActions;
            DefaultRuleCooldownSeconds = current.DefaultRuleCooldownSeconds;
            MaxAutomationRecursionDepth = current.MaxAutomationRecursionDepth;
            StorageDirectory = current.StorageDirectory;
            LogDirectory = _logger.LogDirectoryPath;

            QuietHoursEnabled = current.QuietHoursEnabled;
            QuietHoursStart = current.QuietHoursStart;
            QuietHoursEnd = current.QuietHoursEnd;
            MaxNotificationsPerHour = current.MaxNotificationsPerHour;
            MaxRuleExecutionsPerMinute = current.MaxRuleExecutionsPerMinute;
            PanicHotkeyEnabled = current.PanicHotkeyEnabled;
            PanicHotkeyModifiers = current.PanicHotkeyModifiers;
            PanicHotkeyKey = current.PanicHotkeyKey;
            UndoEnabled = current.UndoEnabled;
            UndoWindowMinutes = current.UndoWindowMinutes;

            AutoSwitchContextProfiles = current.AutoSwitchContextProfiles;
            FocusAssistEnabled = current.FocusAssistEnabled;
            DefaultWebhookUrl = current.DefaultWebhookUrl;
            CalendarOutputFolder = current.CalendarOutputFolder;
            SmtpHost = current.SmtpHost;
            SmtpPort = current.SmtpPort;
            SmtpUseSsl = current.SmtpUseSsl;
            SmtpUsername = current.SmtpUsername;
            SmtpFromEmail = current.SmtpFromEmail;

            LocalApiEnabled = current.LocalApiEnabled;
            LocalApiPort = current.LocalApiPort;
            LocalApiToken = current.LocalApiToken;
            DryRunDefaultDays = current.DryRunDefaultDays;
            EnableExternalAiRuleAssistant = current.EnableExternalAiRuleAssistant;
            AiAssistantProvider = current.AiAssistantProvider;
            AiEndpointUrl = current.AiEndpointUrl;
            AiModelName = current.AiModelName;
            HasSavedAiApiKey = !string.IsNullOrWhiteSpace(current.EncryptedAiApiKey);
            AiApiKeyInput = string.Empty;

            DeepFocusThresholdMinutes = current.DeepFocusThresholdMinutes;
            AutoDailyReportEnabled = current.AutoDailyReportEnabled;
            AutoDailyReportTime = current.AutoDailyReportTime;
            AutoWeeklyReportEnabled = current.AutoWeeklyReportEnabled;
            AutoWeeklyReportDay = current.AutoWeeklyReportDay;
            AutoReportShowNotification = current.AutoReportShowNotification;
            AutoReportSendWebhook = current.AutoReportSendWebhook;
            AutoReportSendEmail = current.AutoReportSendEmail;
            AutoReportRecipientEmail = current.AutoReportRecipientEmail;

            CommandPaletteHotkeyEnabled = current.CommandPaletteHotkeyEnabled;
            CommandPaletteHotkeyModifiers = current.CommandPaletteHotkeyModifiers;
            CommandPaletteHotkeyKey = current.CommandPaletteHotkeyKey;
            GuestModeHotkeyEnabled = current.GuestModeHotkeyEnabled;
            GuestModeHotkeyModifiers = current.GuestModeHotkeyModifiers;
            GuestModeHotkeyKey = current.GuestModeHotkeyKey;
            CycleProfileHotkeyEnabled = current.CycleProfileHotkeyEnabled;
            CycleProfileHotkeyModifiers = current.CycleProfileHotkeyModifiers;
            CycleProfileHotkeyKey = current.CycleProfileHotkeyKey;
            ToggleAutomationHotkeyEnabled = current.ToggleAutomationHotkeyEnabled;
            ToggleAutomationHotkeyModifiers = current.ToggleAutomationHotkeyModifiers;
            ToggleAutomationHotkeyKey = current.ToggleAutomationHotkeyKey;
            RefreshHotkeyStatusText();

            RebuildLocalizedOptions();
        }
        finally
        {
            _isLoading = false;
        }

        await LoadCategoriesAsync();
        await LoadVariablesAsync();
        await LoadContextProfilesAsync();
        await LoadPluginsAsync();
        await RefreshHealthAsync();
    }

    private AppSettings BuildSettingsSnapshot()
    {
        var snap = _settingsService.Current.Clone();
        snap.Language = _selectedLanguage;
        snap.ThemeMode = _selectedThemeMode;
        snap.StyleProfile = _selectedStyleProfile;
        snap.AccentPreset = _selectedAccentPreset;
        snap.CustomAccentHex = ContrastHelper.TryParseHexColor(_customAccentHex, out _) ? _customAccentHex.Trim() : "#6366F1";
        snap.UiDensity = _selectedUiDensity;
        snap.CornerStyle = _selectedCornerStyle;
        snap.BorderContrast = _selectedBorderContrast;
        snap.FontScale = _selectedFontScale;
        snap.CompactSidebar = CompactSidebar;

        snap.PowerSavingMode = PowerSavingMode;
        snap.DisableVisualEffects = PowerSavingMode || DisableVisualEffects;
        snap.RespectSystemReducedMotion = RespectSystemReducedMotion;
        snap.UseEventDrivenMonitoring = UseEventDrivenMonitoring;
        snap.AutoArchiveDays = AutoArchiveDays;
        snap.AutoCompactDatabase = AutoCompactDatabase;

        snap.DailyFocusGoalMinutes = DailyFocusGoalMinutes;
        snap.EnableBreakReminder = EnableBreakReminder;
        snap.BreakReminderMinutes = BreakReminderMinutes;
        snap.ConfirmBeforeExit = ConfirmBeforeExit;

        snap.MonitoringIntervalMs = MonitoringIntervalMs;
        snap.IdleThresholdSeconds = IdleThresholdSeconds;
        snap.ExcludeIdleFromStatistics = ExcludeIdleFromStatistics;
        snap.RecordIdleSeparately = RecordIdleSeparately;
        snap.CaptureWindowTitles = CaptureWindowTitles;

        snap.CountOnlyMode = CountOnlyMode;
        snap.EncryptWindowTitles = EncryptWindowTitles;
        snap.PrivacyTitleExclusionRules = PrivacyTitleExclusionRules ?? string.Empty;
        snap.IsGuestMode = IsGuestMode;

        snap.AutoBackupEnabled = AutoBackupEnabled;
        snap.AutoBackupIntervalHours = AutoBackupIntervalHours;
        snap.MaxBackupRetentionCount = MaxBackupRetentionCount;
        snap.IncludeHistoryInBackup = IncludeHistoryInBackup;
        snap.AutoSyncEnabled = AutoSyncEnabled;
        snap.SyncFolderPath = SyncFolderPath?.Trim() ?? string.Empty;

        snap.StartWithWindows = StartWithWindows;
        snap.MinimizeToTray = MinimizeToTray;
        snap.EnableNotifications = EnableNotifications;
        snap.AllowCustomCommands = AllowCustomCommands;
        snap.ConfirmDestructiveActions = ConfirmDestructiveActions;
        snap.DefaultRuleCooldownSeconds = DefaultRuleCooldownSeconds;
        snap.MaxAutomationRecursionDepth = MaxAutomationRecursionDepth;
        snap.StorageDirectory = StorageDirectory;

        snap.QuietHoursEnabled = QuietHoursEnabled;
        snap.QuietHoursStart = QuietHoursStart?.Trim() ?? "22:00";
        snap.QuietHoursEnd = QuietHoursEnd?.Trim() ?? "07:00";
        snap.MaxNotificationsPerHour = MaxNotificationsPerHour;
        snap.MaxRuleExecutionsPerMinute = MaxRuleExecutionsPerMinute;
        snap.PanicHotkeyEnabled = PanicHotkeyEnabled;
        snap.PanicHotkeyModifiers = PanicHotkeyModifiers?.Trim() ?? "Ctrl+Alt+Shift";
        snap.PanicHotkeyKey = PanicHotkeyKey?.Trim() ?? "P";
        snap.UndoEnabled = UndoEnabled;
        snap.UndoWindowMinutes = UndoWindowMinutes;

        snap.AutoSwitchContextProfiles = AutoSwitchContextProfiles;
        snap.FocusAssistEnabled = FocusAssistEnabled;
        snap.DefaultWebhookUrl = DefaultWebhookUrl?.Trim() ?? string.Empty;
        snap.CalendarOutputFolder = CalendarOutputFolder?.Trim() ?? string.Empty;
        snap.SmtpHost = SmtpHost?.Trim() ?? string.Empty;
        snap.SmtpPort = Math.Clamp(SmtpPort, 1, 65535);
        snap.SmtpUseSsl = SmtpUseSsl;
        snap.SmtpUsername = SmtpUsername?.Trim() ?? string.Empty;
        snap.SmtpFromEmail = SmtpFromEmail?.Trim() ?? string.Empty;

        snap.LocalApiEnabled = LocalApiEnabled;
        snap.LocalApiPort = Math.Clamp(LocalApiPort, 1025, 65535);
        snap.LocalApiToken = string.IsNullOrWhiteSpace(LocalApiToken) ? snap.LocalApiToken : LocalApiToken.Trim();
        if (snap.LocalApiEnabled && string.IsNullOrWhiteSpace(snap.LocalApiToken))
        {
            snap.LocalApiToken = LocalApiServerService.GenerateSecureToken();
            LocalApiToken = snap.LocalApiToken;
        }
        snap.DryRunDefaultDays = Math.Clamp(DryRunDefaultDays, 1, 90);
        snap.EnableExternalAiRuleAssistant = EnableExternalAiRuleAssistant;
        snap.AiAssistantProvider = AiAssistantProvider;
        snap.AiEndpointUrl = AiEndpointUrl?.Trim() ?? string.Empty;
        snap.AiModelName = AiModelName?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(AiApiKeyInput))
        {
            snap.EncryptedAiApiKey = DpapiSecretProtector.Protect(AiApiKeyInput.Trim());
        }

        snap.DeepFocusThresholdMinutes = Math.Clamp(DeepFocusThresholdMinutes, 10, 240);
        if (CategoryFocusWeights.Count > 0)
        {
            snap.CategoryFocusWeights = CategoryFocusWeights
                .ToDictionary(w => w.CategoryName, w => w.Weight, StringComparer.OrdinalIgnoreCase);
        }

        snap.AutoDailyReportEnabled = AutoDailyReportEnabled;
        snap.AutoDailyReportTime = string.IsNullOrWhiteSpace(AutoDailyReportTime) ? "19:30" : AutoDailyReportTime.Trim();
        snap.AutoWeeklyReportEnabled = AutoWeeklyReportEnabled;
        snap.AutoWeeklyReportDay = AutoWeeklyReportDay;
        snap.AutoReportShowNotification = AutoReportShowNotification;
        snap.AutoReportSendWebhook = AutoReportSendWebhook;
        snap.AutoReportSendEmail = AutoReportSendEmail;
        snap.AutoReportRecipientEmail = AutoReportRecipientEmail?.Trim() ?? string.Empty;

        snap.CommandPaletteHotkeyEnabled = CommandPaletteHotkeyEnabled;
        snap.CommandPaletteHotkeyModifiers = string.IsNullOrWhiteSpace(CommandPaletteHotkeyModifiers) ? "Ctrl+Alt" : CommandPaletteHotkeyModifiers.Trim();
        snap.CommandPaletteHotkeyKey = string.IsNullOrWhiteSpace(CommandPaletteHotkeyKey) ? "K" : CommandPaletteHotkeyKey.Trim();
        snap.GuestModeHotkeyEnabled = GuestModeHotkeyEnabled;
        snap.GuestModeHotkeyModifiers = string.IsNullOrWhiteSpace(GuestModeHotkeyModifiers) ? "Ctrl+Alt+Shift" : GuestModeHotkeyModifiers.Trim();
        snap.GuestModeHotkeyKey = string.IsNullOrWhiteSpace(GuestModeHotkeyKey) ? "G" : GuestModeHotkeyKey.Trim();
        snap.CycleProfileHotkeyEnabled = CycleProfileHotkeyEnabled;
        snap.CycleProfileHotkeyModifiers = string.IsNullOrWhiteSpace(CycleProfileHotkeyModifiers) ? "Ctrl+Alt+Shift" : CycleProfileHotkeyModifiers.Trim();
        snap.CycleProfileHotkeyKey = string.IsNullOrWhiteSpace(CycleProfileHotkeyKey) ? "M" : CycleProfileHotkeyKey.Trim();
        snap.ToggleAutomationHotkeyEnabled = ToggleAutomationHotkeyEnabled;
        snap.ToggleAutomationHotkeyModifiers = string.IsNullOrWhiteSpace(ToggleAutomationHotkeyModifiers) ? "Ctrl+Alt+Shift" : ToggleAutomationHotkeyModifiers.Trim();
        snap.ToggleAutomationHotkeyKey = string.IsNullOrWhiteSpace(ToggleAutomationHotkeyKey) ? "R" : ToggleAutomationHotkeyKey.Trim();
        return snap;
    }

    private async Task PersistAppearancePreviewAsync()
    {
        try
        {
            var preview = BuildSettingsSnapshot();
            _themeService.Apply(preview);
            LocalizationManager.SetLanguage(_selectedLanguage);
            await SaveSettingsInternalAsync(showFeedback: false);
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(SettingsViewModel), $"Error aplicando vista previa de apariencia: {ex.Message}");
        }
    }

    private async Task LoadCategoriesAsync()
    {
        var cats = await _categoryRepository.GetAllAsync();
        Categories.Clear();
        CategoryFocusWeights.Clear();
        var weights = _settingsService.Current.CategoryFocusWeights ?? AppSettings.CreateDefaultCategoryFocusWeights();

        foreach (var c in cats)
        {
            Categories.Add(c);
            double w = weights.TryGetValue(c.Name, out double val) ? val : 1.0;
            CategoryFocusWeights.Add(new CategoryFocusWeightItem
            {
                CategoryName = c.Name,
                Weight = w
            });
        }
    }

    private async Task SaveSettingsAsync()
    {
        await SaveSettingsInternalAsync(showFeedback: true);
    }

    private async Task SaveSettingsInternalAsync(bool showFeedback)
    {
        try
        {
            var updated = BuildSettingsSnapshot();
            _themeService.Apply(updated);
            await _settingsService.SaveAsync(updated);
            _hotkeyService?.ApplySettings(updated);
            RefreshHotkeyStatusText();
            if (_localApiService is not null)
            {
                await _localApiService.ApplySettingsAsync(updated);
                OnPropertyChanged(nameof(LocalApiStatusText));
            }
            if (_monitorService is not null && _monitorService.IsGuestMode != updated.IsGuestMode)
            {
                await _monitorService.SetGuestModeAsync(updated.IsGuestMode);
            }
            if (showFeedback)
            {
                await LoadAsync();
                StatusMessage = LocalizationManager.Get("Set_SavedOk");
            }
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_SaveErrorFormat", ex.Message);
            _logger.Error(nameof(SettingsViewModel), "Error al guardar configuración.", ex);
        }
    }

    private async Task RefreshHealthAsync()
    {
        if (_healthService is null) return;
        try
        {
            var s = await _healthService.CaptureSnapshotAsync();
            HealthCpuText = $"{s.CpuUsagePercent:F2} %";
            HealthRamText = $"{s.WorkingSetMb:F1} MB / {s.ManagedMemoryMb:F1} MB";
            HealthDbSizeText = $"{(s.DatabaseSizeBytes / (1024.0 * 1024.0)):F2} MB (+ {(s.WalSizeBytes / 1024.0):F0} KB WAL)";
            HealthLatencyText = $"{s.LastMonitorLatencyMs:F1} ms / {s.AverageMonitorLatencyMs:F1} ms";
            HealthHookModeText = LocalizationManager.Get(s.EventHookActive ? "Set_HealthHookActive" : "Set_HealthHookFallback");
            var batteryPct = s.BatteryPercent >= 0 ? $" ({s.BatteryPercent}%)" : string.Empty;
            HealthPowerText = LocalizationManager.Get(s.IsOnBattery ? "Set_HealthPowerBattery" : "Set_HealthPowerAC") + batteryPct;
            HealthSessionsCountText = $"{s.TotalSessionsCount:N0} / {s.DailySummaryRowsCount:N0}";

            RecentErrors.Clear();
            foreach (var err in s.RecentErrors)
            {
                RecentErrors.Add(err);
            }
            OnPropertyChanged(nameof(HasRecentErrors));
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(SettingsViewModel), $"No se pudo leer estado de salud: {ex.Message}");
        }
    }

    private async Task CompactDatabaseAsync()
    {
        if (_healthService is null) return;
        try
        {
            var result = await _healthService.CompactDatabaseAsync();
            await RefreshHealthAsync();
            StatusMessage = LocalizationManager.Format("Set_HealthMaintDoneFormat", result.ArchivedSessionsCount, Math.Max(0, result.ReclaimedBytes / 1024));
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_SaveErrorFormat", ex.Message);
        }
    }

    private async Task ArchiveHistoryAsync()
    {
        if (_healthService is null) return;
        try
        {
            var result = await _healthService.ArchiveOldHistoryAsync();
            await RefreshHealthAsync();
            StatusMessage = LocalizationManager.Format("Set_HealthMaintDoneFormat", result.ArchivedSessionsCount, Math.Max(0, result.ReclaimedBytes / 1024));
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_SaveErrorFormat", ex.Message);
        }
    }

    private async Task CleanLogsAsync()
    {
        if (_healthService is null) return;
        int removed = _healthService.CleanOldLogsAsync(retentionDays: 14);
        await RefreshHealthAsync();
        StatusMessage = LocalizationManager.Format("Set_HealthLogsCleanedFormat", removed);
    }

    private async Task ScrubSavedTitlesAsync()
    {
        if (_activityRepository is null) return;

        var confirm = System.Windows.MessageBox.Show(
            LocalizationManager.Get("Set_ScrubTitlesConfirm"),
            LocalizationManager.Get("Set_ScrubTitlesBtn"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        int scrubbed = await _activityRepository.ScrubAllWindowTitlesAsync();
        StatusMessage = LocalizationManager.Format("Set_ScrubTitlesDoneFormat", scrubbed);
    }

    private async Task CreateBackupAsync()
    {
        if (_backupService is null) return;
        try
        {
            Directory.CreateDirectory(_backupService.BackupsDirectory);
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = LocalizationManager.Get("Set_CreateBackupBtn"),
                InitialDirectory = _backupService.BackupsDirectory,
                Filter = "ChronoRule Backup (*.crbak)|*.crbak",
                FileName = $"chronorule-backup-{DateTime.Now:yyyyMMdd-HHmm}.crbak"
            };
            if (dialog.ShowDialog() != true) return;

            var path = await _backupService.CreateBackupAsync(
                dialog.FileName,
                passphrase: string.IsNullOrWhiteSpace(BackupPassphrase) ? null : BackupPassphrase,
                includeHistory: IncludeHistoryInBackup);
            StatusMessage = LocalizationManager.Format("Set_BackupCreatedFormat", path);
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_BackupErrorFormat", ex.Message);
        }
    }

    private async Task PreviewBackupForRestoreAsync()
    {
        if (_backupService is null) return;
        try
        {
            var initialDir = Directory.Exists(_backupService.BackupsDirectory) ? _backupService.BackupsDirectory : StorageDirectory;
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = LocalizationManager.Get("Set_RestoreBackupBtn"),
                InitialDirectory = initialDir,
                Filter = "ChronoRule Backup (*.crbak;*.json)|*.crbak;*.json"
            };
            if (dialog.ShowDialog() != true) return;

            var pass = string.IsNullOrWhiteSpace(BackupPassphrase) ? null : BackupPassphrase;
            var preview = await _backupService.PreviewBackupAsync(dialog.FileName, pass);
            if (preview.RequiresPassphrase)
            {
                ClearBackupPreview();
                StatusMessage = LocalizationManager.Get("Bak_PassphraseRequired");
                return;
            }

            _pendingRestoreFilePath = dialog.FileName;
            PreviewSummaryText = LocalizationManager.Format(
                "Set_PreviewSummaryFormat",
                string.IsNullOrWhiteSpace(preview.MachineName) ? "—" : preview.MachineName,
                preview.CreatedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),
                preview.CategoryCount,
                preview.RuleCount,
                preview.DailySummaryCount,
                preview.SessionCount);
            PreviewWarningsText = preview.SecurityWarnings.Count > 0
                ? LocalizationManager.Format("Set_PreviewWarningsFormat", string.Join(" | ", preview.SecurityWarnings))
                : LocalizationManager.Get("Set_PreviewNoWarnings");

            PreviewRuleNames.Clear();
            foreach (var name in preview.RuleNames.Take(12))
            {
                PreviewRuleNames.Add(name);
            }
            HasBackupPreview = true;
        }
        catch (Exception ex)
        {
            ClearBackupPreview();
            StatusMessage = LocalizationManager.Format("Set_BackupErrorFormat", ex.Message);
        }
    }

    private async Task ConfirmRestoreBackupAsync()
    {
        if (_backupService is null || string.IsNullOrWhiteSpace(_pendingRestoreFilePath)) return;
        try
        {
            var pass = string.IsNullOrWhiteSpace(BackupPassphrase) ? null : BackupPassphrase;
            var result = await _backupService.RestoreBackupAsync(_pendingRestoreFilePath, pass, restoreHistory: true, overwriteRules: false);
            _themeService.Apply(_settingsService.Current);
            await _automationEngine.ReloadRulesAsync();
            ClearBackupPreview();
            await LoadAsync();
            StatusMessage = LocalizationManager.Format(
                "Set_BackupRestoredFormat",
                result.RestoredCategories,
                result.RestoredRules,
                result.RestoredSummaryRows);
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_BackupErrorFormat", ex.Message);
        }
    }

    private void ClearBackupPreview()
    {
        HasBackupPreview = false;
        _pendingRestoreFilePath = string.Empty;
        PreviewSummaryText = string.Empty;
        PreviewWarningsText = string.Empty;
        PreviewRuleNames.Clear();
    }

    private void BrowseSyncFolder()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = LocalizationManager.Get("Set_SyncFolderLabel"),
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(SyncFolderPath) ? SyncFolderPath : StorageDirectory
        };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(dialog.SelectedPath))
        {
            SyncFolderPath = dialog.SelectedPath;
        }
    }

    private async Task SyncNowAsync()
    {
        if (_backupService is null) return;
        if (string.IsNullOrWhiteSpace(SyncFolderPath))
        {
            StatusMessage = LocalizationManager.Get("Set_SyncFolderRequired");
            return;
        }

        try
        {
            await SaveSettingsInternalAsync(showFeedback: false);
            var result = await _backupService.SyncWithFolderAsync(SyncFolderPath);
            await _automationEngine.ReloadRulesAsync();
            await RefreshHealthAsync();
            StatusMessage = LocalizationManager.Format("Set_SyncDoneFormat", result.ImportedRules, result.MergedSummaryRows);
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_BackupErrorFormat", ex.Message);
        }
    }

    private async Task ResetDefaultsAsync()
    {
        var confirm = System.Windows.MessageBox.Show(
            LocalizationManager.Get("Set_ConfirmResetMsg"),
            LocalizationManager.Get("Set_ConfirmResetTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        var reset = await _settingsService.ResetToDefaultsAsync();
        _themeService.Apply(reset);
        await LoadAsync();
        StatusMessage = LocalizationManager.Get("Set_ResetDone");
    }

    private async Task AddCategoryAsync()
    {
        if (string.IsNullOrWhiteSpace(NewCategoryName))
        {
            StatusMessage = LocalizationManager.Get("Set_CatInvalid");
            return;
        }

        try
        {
            var existing = await _categoryRepository.GetByNameAsync(NewCategoryName);
            if (existing is not null)
            {
                StatusMessage = LocalizationManager.Format("Set_CatExistsFormat", NewCategoryName);
                return;
            }

            await _categoryRepository.CreateAsync(new Category
            {
                Name = NewCategoryName.Trim(),
                ColorHex = string.IsNullOrWhiteSpace(NewCategoryColor) ? "#4F46E5" : NewCategoryColor.Trim(),
                IsDefault = false,
                SortOrder = Categories.Count + 1
            });

            NewCategoryName = string.Empty;
            await LoadCategoriesAsync();
            StatusMessage = LocalizationManager.Get("Set_CatAdded");
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_CatErrorFormat", ex.Message);
        }
    }

    private async Task DeleteCategoryAsync(Category? category)
    {
        if (category is null || category.IsDefault)
        {
            StatusMessage = LocalizationManager.Get("Set_CatDefaultLocked");
            return;
        }

        var fallback = Categories.FirstOrDefault(c => c.IsDefault) ?? Categories.First();
        await _categoryRepository.DeleteAsync(category.Id, fallback.Id);
        await LoadCategoriesAsync();
        StatusMessage = LocalizationManager.Format("Set_CatDeletedFormat", category.Name);
    }

    private async Task ExportJsonAsync()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = LocalizationManager.Get("Set_ExportJson"),
            Filter = "JSON (*.json)|*.json",
            FileName = $"chronorule-backup-{DateTime.Now:yyyyMMdd}.json"
        };

        if (dialog.ShowDialog() != true) return;

        await _portabilityService.ExportConfigurationAsync(dialog.FileName);
        StatusMessage = LocalizationManager.Format("Set_ExportedJsonFormat", dialog.FileName);
    }

    private async Task ImportJsonAsync()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = LocalizationManager.Get("Set_ImportJson"),
            Filter = "JSON (*.json)|*.json"
        };

        if (dialog.ShowDialog() != true) return;

        var result = await _portabilityService.ImportConfigurationAsync(dialog.FileName);
        _themeService.Apply(_settingsService.Current);
        await _automationEngine.ReloadRulesAsync();
        await LoadAsync();
        StatusMessage = LocalizationManager.Format(
            "Set_ImportedJsonFormat",
            result.ImportedCategories,
            result.ImportedMappings,
            result.ImportedRules);
    }

    private async Task ExportCsvAsync()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = LocalizationManager.Get("Set_ExportCsv"),
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"chronorule-actividad-{DateTime.Now:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog() != true) return;

        await _portabilityService.ExportActivityCsvAsync(dialog.FileName, DateTime.Today.AddDays(-30), DateTime.Today);
        StatusMessage = LocalizationManager.Format("Set_ExportedCsvFormat", dialog.FileName);
    }

    private async Task LoadVariablesAsync()
    {
        if (_variableService is null) return;
        try
        {
            var vars = await _variableService.GetAllAsync();
            Variables.Clear();
            foreach (var v in vars)
            {
                Variables.Add(v);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(SettingsViewModel), $"No se pudieron cargar variables: {ex.Message}");
        }
    }

    private async Task SaveVariableAsync()
    {
        if (_variableService is null) return;
        if (string.IsNullOrWhiteSpace(NewVarKey))
        {
            StatusMessage = LocalizationManager.Get("Sec_VarKeyRequired");
            return;
        }

        await _variableService.SetAsync(NewVarScope, NewVarKey.Trim(), NewVarDataType, NewVarValue);
        NewVarKey = string.Empty;
        NewVarValue = string.Empty;
        await LoadVariablesAsync();
        StatusMessage = LocalizationManager.Get("Set_VarSavedOk");
    }

    private async Task DeleteVariableAsync(AutomationVariable? variable)
    {
        if (_variableService is null || variable is null) return;
        await _variableService.DeleteAsync(variable.Id);
        await LoadVariablesAsync();
        StatusMessage = LocalizationManager.Get("Set_VarDeletedOk");
    }

    private async Task ResetDailyVariablesAsync()
    {
        if (_variableService is null) return;
        await _variableService.ResetDailyStateAsync();
        await LoadVariablesAsync();
        StatusMessage = LocalizationManager.Get("Set_VarDailyResetOk");
    }

    private async Task LoadContextProfilesAsync()
    {
        if (_contextProfileService is null) return;
        try
        {
            var list = await _contextProfileService.GetAllAsync();
            ContextProfiles.Clear();
            foreach (var p in list)
            {
                ContextProfiles.Add(p);
            }
            ActiveContextProfileName = _contextProfileService.ActiveProfile?.Name ?? "—";
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(SettingsViewModel), $"No se pudieron cargar perfiles de contexto: {ex.Message}");
        }
    }

    private async Task ActivateProfileAsync(ContextProfile? profile)
    {
        if (_contextProfileService is null || profile is null) return;
        await _contextProfileService.SetActiveProfileAsync(profile.Id, isAutomatic: false, reason: "Activado desde Configuración");
        await LoadContextProfilesAsync();
        ContextProfilesUpdated?.Invoke(this, EventArgs.Empty);
        StatusMessage = LocalizationManager.Format("Status_ProfileActivatedFormat", profile.Name);
    }

    private void LoadProfileDraft(ContextProfile? profile)
    {
        if (profile is null) return;
        _editingProfileId = profile.Id;
        ProfileName = profile.Name;
        ProfileDescription = profile.Description;
        ProfileColorHex = profile.ColorHex;
        ProfileSuppressNotifications = profile.SuppressNotifications;
        ProfileWindowLayout = profile.WindowLayoutPreset;
        ProfileAutoWifiSsids = profile.AutoMatchWifiSsids;
        ProfileAutoProcessNames = profile.AutoMatchProcessNames;
        ProfileAutoOnlyOnBattery = profile.AutoMatchOnlyOnBattery;
        ProfileAutoRequiresExternalMonitor = profile.AutoMatchRequiresExternalMonitor;
        ProfileAutoCameraOrMicActive = profile.AutoMatchCameraOrMicActive;
        ProfileAutoTimeStart = profile.AutoMatchTimeStart;
        ProfileAutoTimeEnd = profile.AutoMatchTimeEnd;
    }

    private void ResetProfileDraft()
    {
        _editingProfileId = null;
        ProfileName = string.Empty;
        ProfileDescription = string.Empty;
        ProfileColorHex = "#6366F1";
        ProfileSuppressNotifications = false;
        ProfileWindowLayout = WindowLayoutPreset.CenterFocus;
        ProfileAutoWifiSsids = string.Empty;
        ProfileAutoProcessNames = string.Empty;
        ProfileAutoOnlyOnBattery = false;
        ProfileAutoRequiresExternalMonitor = false;
        ProfileAutoCameraOrMicActive = false;
        ProfileAutoTimeStart = string.Empty;
        ProfileAutoTimeEnd = string.Empty;
    }

    private async Task SaveProfileAsync()
    {
        if (_contextProfileService is null) return;
        if (string.IsNullOrWhiteSpace(ProfileName))
        {
            StatusMessage = LocalizationManager.Get("Sec_ProfileRequired");
            return;
        }

        var existing = _editingProfileId.HasValue
            ? ContextProfiles.FirstOrDefault(p => p.Id == _editingProfileId.Value)
            : null;

        var profile = existing is not null ? existing.Clone() : new ContextProfile();
        profile.Name = ProfileName.Trim();
        profile.Description = ProfileDescription.Trim();
        profile.ColorHex = ContrastHelper.TryParseHexColor(ProfileColorHex, out _) ? ProfileColorHex.Trim() : "#6366F1";
        profile.IsEnabled = true;
        profile.SuppressNotifications = ProfileSuppressNotifications;
        profile.WindowLayoutPreset = ProfileWindowLayout;
        profile.AutoMatchWifiSsids = ProfileAutoWifiSsids.Trim();
        profile.AutoMatchProcessNames = ProfileAutoProcessNames.Trim();
        profile.AutoMatchOnlyOnBattery = ProfileAutoOnlyOnBattery;
        profile.AutoMatchRequiresExternalMonitor = ProfileAutoRequiresExternalMonitor;
        profile.AutoMatchCameraOrMicActive = ProfileAutoCameraOrMicActive;
        profile.AutoMatchTimeStart = ProfileAutoTimeStart.Trim();
        profile.AutoMatchTimeEnd = ProfileAutoTimeEnd.Trim();

        await _contextProfileService.SaveProfileAsync(profile);
        ResetProfileDraft();
        await LoadContextProfilesAsync();
        ContextProfilesUpdated?.Invoke(this, EventArgs.Empty);
        StatusMessage = LocalizationManager.Format("Set_ProfileSavedFormat", profile.Name);
    }

    private async Task DeleteProfileAsync(ContextProfile? profile)
    {
        if (_contextProfileService is null || profile is null) return;
        if (profile.IsDefault)
        {
            StatusMessage = LocalizationManager.Get("Set_ProfileDefaultLocked");
            return;
        }

        await _contextProfileService.DeleteProfileAsync(profile.Id);
        if (_editingProfileId == profile.Id) ResetProfileDraft();
        await LoadContextProfilesAsync();
        ContextProfilesUpdated?.Invoke(this, EventArgs.Empty);
        StatusMessage = LocalizationManager.Format("Set_ProfileDeletedFormat", profile.Name);
    }

    private void BrowseCalendarFolder()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = LocalizationManager.Get("Set_CalendarFolderLabel")
        };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            CalendarOutputFolder = dialog.SelectedPath;
        }
    }

    private void OpenFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(SettingsViewModel), $"No se pudo abrir carpeta '{path}': {ex.Message}");
        }
    }

    private Task LoadPluginsAsync()
    {
        Plugins.Clear();
        if (_pluginService is not null)
        {
            foreach (var p in _pluginService.GetAllPlugins())
            {
                Plugins.Add(p);
            }
        }
        OnPropertyChanged(nameof(HasPlugins));
        return Task.CompletedTask;
    }

    private async Task ReloadPluginsAsync()
    {
        if (_pluginService is null) return;
        await _pluginService.ReloadPluginsAsync();
        await LoadPluginsAsync();
        StatusMessage = LocalizationManager.Format("Set_PluginsReloadedFormat", Plugins.Count);
    }

    private async Task ApprovePluginAsync(PluginStateRecord? plugin)
    {
        if (_pluginService is null || plugin is null) return;
        await _pluginService.ApprovePluginAsync(plugin.Manifest.PluginId);
        await LoadPluginsAsync();
        StatusMessage = LocalizationManager.Format("Set_PluginApprovedFormat", plugin.Manifest.Name);
    }

    private async Task RejectPluginAsync(PluginStateRecord? plugin, bool revoke)
    {
        if (_pluginService is null || plugin is null) return;
        await _pluginService.RejectPluginAsync(plugin.Manifest.PluginId, revoke);
        await LoadPluginsAsync();
        StatusMessage = LocalizationManager.Format(revoke ? "Set_PluginRevokedFormat" : "Set_PluginRejectedFormat", plugin.Manifest.Name);
    }

    private async Task CreateSamplePluginAsync()
    {
        if (_pluginService is not PluginService concrete) return;
        var path = await concrete.CreateSamplePluginManifestAsync();
        await LoadPluginsAsync();
        StatusMessage = LocalizationManager.Format("Set_SamplePluginCreatedFormat", path);
    }

    private void RegenerateApiToken()
    {
        LocalApiToken = LocalApiServerService.GenerateSecureToken();
        StatusMessage = LocalizationManager.Get("Set_ApiTokenRegenerated");
    }

    private void CopyApiToken()
    {
        if (string.IsNullOrWhiteSpace(LocalApiToken)) return;
        try
        {
            System.Windows.Clipboard.SetText(LocalApiToken);
            StatusMessage = LocalizationManager.Get("Set_ApiTokenCopied");
        }
        catch
        {
        }
    }

    private void ClearAiApiKey()
    {
        var updated = _settingsService.Current.Clone();
        updated.EncryptedAiApiKey = string.Empty;
        AiApiKeyInput = string.Empty;
        HasSavedAiApiKey = false;
        _ = _settingsService.SaveAsync(updated);
        StatusMessage = LocalizationManager.Get("Set_AiKeyCleared");
    }

    private void RefreshHotkeyStatusText()
    {
        if (_hotkeyService is null)
        {
            HotkeyRegistrationStatusText = string.Empty;
            return;
        }

        HotkeyRegistrationStatusText = _hotkeyService.LastRegistrationWarnings.Count == 0
            ? LocalizationManager.Get("Set_HotkeysAllOk")
            : LocalizationManager.Format("Set_HotkeysWarnFormat", string.Join(" · ", _hotkeyService.LastRegistrationWarnings));
    }

    private async Task SendReportNowAsync()
    {
        if (_usageReportService is null) return;
        try
        {
            await SaveSettingsInternalAsync(showFeedback: false);
            var doc = await _usageReportService.BuildReportAsync(DateTime.Today, DateTime.Today, "Daily");
            await _usageReportService.DispatchReportAsync(
                doc,
                AutoReportShowNotification,
                AutoReportSendWebhook,
                AutoReportSendEmail);
            StatusMessage = LocalizationManager.Format("Set_ReportDispatchedFormat", doc.SavedFilePath ?? doc.Title);
        }
        catch (Exception ex)
        {
            StatusMessage = LocalizationManager.Format("Set_SaveErrorFormat", ex.Message);
        }
    }
}
