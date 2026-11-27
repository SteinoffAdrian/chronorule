using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed record RuleTargetOption(Guid Id, string Name);

public enum FlowInsertTarget
{
    Root = 0,
    SelectedThenOrLoopBody = 1,
    SelectedElse = 2,
    SelectedParallelNewBranch = 3
}

public sealed class FlowTreeDisplayItem
{
    public FlowStep Step { get; init; } = new();
    public List<FlowStep> OwnerList { get; init; } = new();
    public string BranchBadge { get; init; } = "Main";
    public Thickness IndentMargin { get; init; }
    public string HeaderText => Step.Summary;
    public string DetailText => string.IsNullOrWhiteSpace(Step.Label)
        ? $"#{Step.Id}"
        : $"#{Step.Id} · {Step.Label}";
}

public sealed class RuleEditorViewModel : ObservableObject
{
    private readonly AutomationRule _sourceRule;
    private readonly SecurityGuard _securityGuard;
    private readonly IWindowDetector? _windowDetector;
    private readonly IReadOnlyList<AutomationRule> _existingRules;
    private readonly IReadOnlyList<ContextProfile> _existingProfiles;
    private readonly IRuleDiagnosticsService? _diagnosticsService;
    private readonly IRuleSimulatorService? _simulatorService;
    private readonly INaturalLanguageRuleParser? _nlpParser;
    private readonly IPluginService? _pluginService;

    private string _name = string.Empty;
    private string _description = string.Empty;
    private bool _isEnabled = true;
    private int _cooldownSeconds = 30;
    private bool _stopOnActionError = true;
    private int _priority = 50;
    private bool _ignoreQuietHours;
    private bool _bypassGlobalRateLimit;
    private ConditionMatchMode _conditionMatchMode = ConditionMatchMode.All;
    private string _validationError = string.Empty;

    // Trigger properties
    private TriggerType _selectedTriggerType;
    private string _scheduleTimeText = "08:00";
    private ScheduleRecurrence _selectedRecurrence = ScheduleRecurrence.Daily;
    private DateTime _oneTimeDate = DateTime.Today;
    private string _triggerTargetProcess = string.Empty;
    private string _triggerTargetWindowTitle = string.Empty;
    private string _triggerTargetTabId = string.Empty;
    private TitleMatchMode _triggerTitleMatchMode = TitleMatchMode.Contains;
    private int _triggerThresholdMinutes = 15;
    private int _triggerIntervalMinutes = 30;
    private int _triggerResumeIdleMinutes = 15;
    private bool _trigMon = true, _trigTue = true, _trigWed = true, _trigThu = true, _trigFri = true, _trigSat, _trigSun;
    // Part 3 Trigger fields
    private WifiTriggerMode _triggerWifiMode = WifiTriggerMode.AnyChange;
    private string _triggerTargetWifiSsid = string.Empty;
    private int _triggerBatteryPercentThreshold = 20;
    private bool _triggerRequirePluggedIn;
    private bool _triggerRequireExternalMonitor = true;
    private AudioTriggerMode _triggerAudioMode = AudioTriggerMode.Connected;
    private bool _triggerSessionLocked = true;
    private string _triggerWatchedFolderPath = string.Empty;
    private string _triggerWatchedFileExtension = "*";
    private MediaDeviceKind _triggerMediaKind = MediaDeviceKind.Any;
    private bool _triggerMediaExpectActive = true;
    private ContextProfile? _selectedTriggerContextProfile;

    // Condition editor fields
    private ConditionType _newConditionType = ConditionType.TimeRange;
    private bool _newConditionNegate;
    private string _newConditionStartTime = "08:00";
    private string _newConditionEndTime = "20:00";
    private string _newConditionProcess = string.Empty;
    private string _newConditionWindowTitle = string.Empty;
    private string _newConditionTabId = string.Empty;
    private TitleMatchMode _newConditionTitleMatchMode = TitleMatchMode.Contains;
    private bool _newConditionExpectedIdle;
    private int _newConditionMinMinutes = 30;
    private bool _newConditionMatchAtLeast = true;
    private VariableScope _newConditionVarScope = VariableScope.Global;
    private string _newConditionVarKey = string.Empty;
    private VariableCompareOperator _newConditionVarOperator = VariableCompareOperator.Equals;
    private string _newConditionVarExpectedValue = string.Empty;
    private string _newConditionStepIdFilter = string.Empty;
    private bool _condMon = true, _condTue = true, _condWed = true, _condThu = true, _condFri = true, _condSat, _condSun;
    // Part 3 Condition fields
    private ContextProfile? _selectedConditionContextProfile;
    private string _newConditionWifiSsid = string.Empty;
    private int _newConditionBatteryPercent = 25;
    private bool _newConditionExpectPluggedIn;
    private MediaDeviceKind _newConditionMediaKind = MediaDeviceKind.Any;

    // Action editor fields
    private ActionType _newActionType = ActionType.ShowNotification;
    private string _newActionStepId = string.Empty;
    private string _newActionExecutable = string.Empty;
    private string _newActionArguments = string.Empty;
    private bool _newActionAllowForceKill;
    private string _newActionFolderPath = string.Empty;
    private string _newActionUrl = string.Empty;
    private string _newActionNotificationTitle = string.Empty;
    private string _newActionNotificationMessage = string.Empty;
    private int _newActionDelaySeconds = 5;
    private string _newActionCommandText = string.Empty;
    private string _newActionWorkingDir = string.Empty;
    private bool _newActionRequireConfirmation = true;
    private string _newActionWindowTitle = string.Empty;
    private string _newActionTabId = string.Empty;
    private TitleMatchMode _newActionTitleMatchMode = TitleMatchMode.Contains;
    private string _newActionClipboardText = string.Empty;
    private string _newActionNoteFileName = "bitacora.txt";
    private string _newActionNoteContent = string.Empty;
    private RuleTargetOption? _selectedTargetRule;
    private VariableScope _newActionVarScope = VariableScope.Global;
    private string _newActionVarKey = string.Empty;
    private VariableDataType _newActionVarDataType = VariableDataType.Text;
    private VariableOperation _newActionVarOperation = VariableOperation.Set;
    private string _newActionVarValue = string.Empty;
    // Part 3 Action fields
    private int _newActionVolumePercent = 50;
    private bool _newActionVolumeMute;
    private int _newActionBrightnessPercent = 75;
    private PowerPlanMode _newActionPowerPlan = PowerPlanMode.Balanced;
    private bool _newActionFocusAssistEnable = true;
    private VirtualDesktopDirection _newActionDesktopDirection = VirtualDesktopDirection.Next;
    private WindowLayoutPreset _newActionWindowLayout = WindowLayoutPreset.LeftHalf;
    private int _newActionMonitorIndex = 2;
    private string _newActionSourceFilePath = string.Empty;
    private string _newActionDestinationPath = string.Empty;
    private string _newActionRenamePattern = string.Empty;
    private int _newActionCleanMaxAgeHours = 24;
    private string _newActionVpnName = string.Empty;
    private bool _newActionVpnDisconnect;
    private string _newActionBlockedDomains = string.Empty;
    private int _newActionBlockDurationMinutes = 30;
    private NetworkBlockAction _newActionNetworkBlockAction = NetworkBlockAction.Block;
    private string _newActionWebhookUrl = string.Empty;
    private string _newActionWebhookPayload = "{\"rule\":\"{rule}\",\"app\":\"{app}\",\"activeMin\":{active_min}}";
    private string _newActionEmailRecipient = string.Empty;
    private string _newActionEmailSubject = "Resumen ChronoRule ({date})";
    private string _newActionEmailBody = "Perfil: {profile}\nMinutos activos: {active_min}\nÚltima app: {app}";
    private string _newActionCalendarTitle = string.Empty;
    private int _newActionCalendarDurationMinutes = 30;
    private ContextProfile? _selectedActionContextProfile;

    // FlowStep editor fields
    private FlowStepType _newFlowStepType = FlowStepType.Action;
    private string _newFlowLabel = string.Empty;
    private int _newFlowRetryCount;
    private int _newFlowRetryDelaySeconds = 2;
    private bool _newFlowUseExponentialBackoff = true;
    private bool _newFlowEnableFallback;
    private ActionType _newFlowFallbackType = ActionType.ShowNotification;
    private string _newFlowFallbackTarget = string.Empty;
    private string _newFlowFallbackMessage = string.Empty;
    private int _newFlowMaxIterations = 5;
    private int _newFlowLoopIntervalSeconds = 5;
    private int _newFlowWaitTimeoutSeconds = 30;
    private ConditionMatchMode _newFlowConditionMatchMode = ConditionMatchMode.All;
    private FlowInsertTarget _selectedFlowInsertTarget = FlowInsertTarget.Root;
    private FlowTreeDisplayItem? _selectedFlowDisplayItem;

    private OpenWindowInfo? _selectedOpenWindow;

    // Part 4: Visual Flow Mode, NLP bar, Live Diagnostics & Plugins
    private bool _isVisualFlowMode;
    private string _nlpPrompt = string.Empty;
    private string _nlpFeedbackText = string.Empty;
    private bool _isNlpGenerating;
    private PluginStateRecord? _selectedTriggerPlugin;
    private PluginComponentSpec? _selectedTriggerPluginComponent;
    private string _triggerPluginParamsText = string.Empty;
    private PluginStateRecord? _selectedConditionPlugin;
    private PluginComponentSpec? _selectedConditionPluginComponent;
    private string _newConditionPluginParamsText = string.Empty;
    private PluginStateRecord? _selectedActionPlugin;
    private PluginComponentSpec? _selectedActionPluginComponent;
    private string _newActionPluginParamsText = string.Empty;

    // Part 6: Live plain-language preview & live validation panel
    private RuleNarrativeReport _liveNarrative = new();
    private RuleLiveValidationSummary _liveValidation = new();
    private bool _isLoadingRuleState;

    public VisualFlowDesignerViewModel FlowDesigner { get; }

    public ObservableCollection<ConditionConfig> Conditions { get; } = new();
    public ObservableCollection<ActionConfig> Actions { get; } = new();
    public ObservableCollection<ActionConfig> FinallyActions { get; } = new();
    public ObservableCollection<ConditionConfig> StagedFlowConditions { get; } = new();
    public List<FlowStep> RootFlowSteps { get; } = new();
    public ObservableCollection<FlowTreeDisplayItem> FlowTreeItems { get; } = new();
    public ObservableCollection<OpenWindowInfo> OpenWindows { get; } = new();
    public ObservableCollection<RuleTargetOption> AvailableTargetRules { get; } = new();
    public ObservableCollection<ContextProfile> AvailableContextProfiles { get; } = new();
    public ObservableCollection<PluginStateRecord> ApprovedPlugins { get; } = new();
    public ObservableCollection<PluginComponentSpec> AvailableTriggerPluginComponents { get; } = new();
    public ObservableCollection<PluginComponentSpec> AvailableConditionPluginComponents { get; } = new();
    public ObservableCollection<PluginComponentSpec> AvailableActionPluginComponents { get; } = new();
    public ObservableCollection<string> LiveStepSentences { get; } = new();
    public ObservableCollection<RuleDiagnosticIssue> LiveValidationIssues { get; } = new();

    public IReadOnlyList<LocalizedOption<TriggerType>> TriggerTypes { get; }
    public IReadOnlyList<LocalizedOption<ScheduleRecurrence>> Recurrences { get; }
    public IReadOnlyList<LocalizedOption<ConditionType>> ConditionTypes { get; }
    public IReadOnlyList<LocalizedOption<ActionType>> ActionTypes { get; }
    public IReadOnlyList<LocalizedOption<TitleMatchMode>> TitleMatchModes { get; }
    public IReadOnlyList<LocalizedOption<ConditionMatchMode>> ConditionMatchModes { get; }
    public IReadOnlyList<LocalizedOption<VariableScope>> VariableScopes { get; }
    public IReadOnlyList<LocalizedOption<VariableDataType>> VariableDataTypes { get; }
    public IReadOnlyList<LocalizedOption<VariableOperation>> VariableOperations { get; }
    public IReadOnlyList<LocalizedOption<VariableCompareOperator>> VariableCompareOperators { get; }
    public IReadOnlyList<LocalizedOption<FlowStepType>> FlowStepTypes { get; }
    public IReadOnlyList<LocalizedOption<FlowInsertTarget>> FlowInsertTargets { get; }
    public IReadOnlyList<LocalizedOption<WifiTriggerMode>> WifiTriggerModes { get; }
    public IReadOnlyList<LocalizedOption<AudioTriggerMode>> AudioTriggerModes { get; }
    public IReadOnlyList<LocalizedOption<MediaDeviceKind>> MediaDeviceKinds { get; }
    public IReadOnlyList<LocalizedOption<PowerPlanMode>> PowerPlanModes { get; }
    public IReadOnlyList<LocalizedOption<WindowLayoutPreset>> WindowLayoutPresets { get; }
    public IReadOnlyList<LocalizedOption<VirtualDesktopDirection>> VirtualDesktopDirections { get; }
    public IReadOnlyList<LocalizedOption<NetworkBlockAction>> NetworkBlockActions { get; }

    public event EventHandler<bool>? CloseRequested;

    public string Name { get => _name; set => SetProperty(ref _name, value); }
    public string Description { get => _description; set => SetProperty(ref _description, value); }
    public bool IsEnabled { get => _isEnabled; set => SetProperty(ref _isEnabled, value); }
    public int CooldownSeconds { get => _cooldownSeconds; set => SetProperty(ref _cooldownSeconds, value); }
    public bool StopOnActionError { get => _stopOnActionError; set => SetProperty(ref _stopOnActionError, value); }
    public int Priority { get => _priority; set => SetProperty(ref _priority, value); }
    public bool IgnoreQuietHours { get => _ignoreQuietHours; set => SetProperty(ref _ignoreQuietHours, value); }
    public bool BypassGlobalRateLimit { get => _bypassGlobalRateLimit; set => SetProperty(ref _bypassGlobalRateLimit, value); }
    public string ValidationError { get => _validationError; private set => SetProperty(ref _validationError, value); }

    public ConditionMatchMode ConditionMatchMode
    {
        get => _conditionMatchMode;
        set
        {
            if (SetProperty(ref _conditionMatchMode, value))
            {
                OnPropertyChanged(nameof(SelectedConditionMatchModeOption));
            }
        }
    }

    public LocalizedOption<ConditionMatchMode>? SelectedConditionMatchModeOption
    {
        get => ConditionMatchModes.FirstOrDefault(x => x.Value == ConditionMatchMode);
        set { if (value is not null) ConditionMatchMode = value.Value; }
    }

    public OpenWindowInfo? SelectedOpenWindow
    {
        get => _selectedOpenWindow;
        set => SetProperty(ref _selectedOpenWindow, value);
    }

    public bool HasWindowDetector => _windowDetector is not null;

    // Trigger properties & visibility
    public TriggerType SelectedTriggerType
    {
        get => _selectedTriggerType;
        set
        {
            if (SetProperty(ref _selectedTriggerType, value))
            {
                OnPropertyChanged(nameof(SelectedTriggerOption));
                OnPropertyChanged(nameof(IsScheduleTrigger));
                OnPropertyChanged(nameof(IsAppOrTabTrigger));
                OnPropertyChanged(nameof(SupportsTriggerTabMatching));
                OnPropertyChanged(nameof(IsThresholdTrigger));
                OnPropertyChanged(nameof(IsDailyActiveTrigger));
                OnPropertyChanged(nameof(IsPeriodicTrigger));
                OnPropertyChanged(nameof(IsResumeTrigger));
                OnPropertyChanged(nameof(IsWifiTrigger));
                OnPropertyChanged(nameof(IsBatteryTrigger));
                OnPropertyChanged(nameof(IsMonitorTrigger));
                OnPropertyChanged(nameof(IsAudioTrigger));
                OnPropertyChanged(nameof(IsSessionLockTrigger));
                OnPropertyChanged(nameof(IsUsbTrigger));
                OnPropertyChanged(nameof(IsWatchedFolderTrigger));
                OnPropertyChanged(nameof(IsClipboardTrigger));
                OnPropertyChanged(nameof(IsMediaTrigger));
                OnPropertyChanged(nameof(IsProfileTrigger));
                OnPropertyChanged(nameof(IsPluginTrigger));
            }
        }
    }

    public LocalizedOption<TriggerType>? SelectedTriggerOption
    {
        get => TriggerTypes.FirstOrDefault(x => x.Value == SelectedTriggerType);
        set { if (value is not null) SelectedTriggerType = value.Value; }
    }

    public bool IsScheduleTrigger => SelectedTriggerType == TriggerType.Schedule;
    public bool IsAppOrTabTrigger => SelectedTriggerType is TriggerType.ApplicationStarted
        or TriggerType.ApplicationClosed
        or TriggerType.ApplicationFocused
        or TriggerType.WindowTitleChanged
        or TriggerType.TabFocused
        or TriggerType.WindowTitleClosed;
    public bool SupportsTriggerTabMatching => SelectedTriggerType is TriggerType.ApplicationFocused
        or TriggerType.WindowTitleChanged
        or TriggerType.TabFocused
        or TriggerType.WindowTitleClosed;
    public bool IsThresholdTrigger => SelectedTriggerType is TriggerType.IdleTimeReached or TriggerType.ContinuousActivityReached or TriggerType.DailyActiveReached;
    public bool IsDailyActiveTrigger => SelectedTriggerType == TriggerType.DailyActiveReached;
    public bool IsPeriodicTrigger => SelectedTriggerType == TriggerType.PeriodicInterval;
    public bool IsResumeTrigger => SelectedTriggerType == TriggerType.ActivityResumed;
    public bool IsWifiTrigger => SelectedTriggerType == TriggerType.WifiChanged;
    public bool IsBatteryTrigger => SelectedTriggerType == TriggerType.BatteryLowOrPowerChanged;
    public bool IsMonitorTrigger => SelectedTriggerType == TriggerType.ExternalMonitorChanged;
    public bool IsAudioTrigger => SelectedTriggerType == TriggerType.AudioDeviceChanged;
    public bool IsSessionLockTrigger => SelectedTriggerType == TriggerType.SessionLockChanged;
    public bool IsUsbTrigger => SelectedTriggerType == TriggerType.UsbDriveInserted;
    public bool IsWatchedFolderTrigger => SelectedTriggerType == TriggerType.WatchedFolderFileCreated;
    public bool IsClipboardTrigger => SelectedTriggerType == TriggerType.ClipboardChanged;
    public bool IsMediaTrigger => SelectedTriggerType == TriggerType.CameraOrMicActiveChanged;
    public bool IsProfileTrigger => SelectedTriggerType == TriggerType.ContextProfileChanged;
    public bool IsPluginTrigger => SelectedTriggerType == TriggerType.PluginEvent;

    public string ScheduleTimeText { get => _scheduleTimeText; set => SetProperty(ref _scheduleTimeText, value); }

    public ScheduleRecurrence SelectedRecurrence
    {
        get => _selectedRecurrence;
        set
        {
            if (SetProperty(ref _selectedRecurrence, value))
            {
                OnPropertyChanged(nameof(SelectedRecurrenceOption));
            }
        }
    }

    public LocalizedOption<ScheduleRecurrence>? SelectedRecurrenceOption
    {
        get => Recurrences.FirstOrDefault(x => x.Value == SelectedRecurrence);
        set { if (value is not null) SelectedRecurrence = value.Value; }
    }

    public DateTime OneTimeDate { get => _oneTimeDate; set => SetProperty(ref _oneTimeDate, value); }
    public string TriggerTargetProcess { get => _triggerTargetProcess; set => SetProperty(ref _triggerTargetProcess, value); }
    public string TriggerTargetWindowTitle { get => _triggerTargetWindowTitle; set => SetProperty(ref _triggerTargetWindowTitle, value); }
    public string TriggerTargetTabId { get => _triggerTargetTabId; set => SetProperty(ref _triggerTargetTabId, value); }

    public TitleMatchMode TriggerTitleMatchMode
    {
        get => _triggerTitleMatchMode;
        set
        {
            if (SetProperty(ref _triggerTitleMatchMode, value))
            {
                OnPropertyChanged(nameof(SelectedTriggerTitleMatchOption));
            }
        }
    }

    public LocalizedOption<TitleMatchMode>? SelectedTriggerTitleMatchOption
    {
        get => TitleMatchModes.FirstOrDefault(x => x.Value == TriggerTitleMatchMode);
        set { if (value is not null) TriggerTitleMatchMode = value.Value; }
    }

    public int TriggerThresholdMinutes { get => _triggerThresholdMinutes; set => SetProperty(ref _triggerThresholdMinutes, value); }
    public int TriggerIntervalMinutes { get => _triggerIntervalMinutes; set => SetProperty(ref _triggerIntervalMinutes, value); }
    public int TriggerResumeIdleMinutes { get => _triggerResumeIdleMinutes; set => SetProperty(ref _triggerResumeIdleMinutes, value); }

    public bool TrigMon { get => _trigMon; set => SetProperty(ref _trigMon, value); }
    public bool TrigTue { get => _trigTue; set => SetProperty(ref _trigTue, value); }
    public bool TrigWed { get => _trigWed; set => SetProperty(ref _trigWed, value); }
    public bool TrigThu { get => _trigThu; set => SetProperty(ref _trigThu, value); }
    public bool TrigFri { get => _trigFri; set => SetProperty(ref _trigFri, value); }
    public bool TrigSat { get => _trigSat; set => SetProperty(ref _trigSat, value); }
    public bool TrigSun { get => _trigSun; set => SetProperty(ref _trigSun, value); }

    public WifiTriggerMode TriggerWifiMode
    {
        get => _triggerWifiMode;
        set { if (SetProperty(ref _triggerWifiMode, value)) OnPropertyChanged(nameof(SelectedTriggerWifiModeOption)); }
    }
    public LocalizedOption<WifiTriggerMode>? SelectedTriggerWifiModeOption
    {
        get => WifiTriggerModes.FirstOrDefault(x => x.Value == TriggerWifiMode);
        set { if (value is not null) TriggerWifiMode = value.Value; }
    }
    public string TriggerTargetWifiSsid { get => _triggerTargetWifiSsid; set => SetProperty(ref _triggerTargetWifiSsid, value); }
    public int TriggerBatteryPercentThreshold { get => _triggerBatteryPercentThreshold; set => SetProperty(ref _triggerBatteryPercentThreshold, value); }
    public bool TriggerRequirePluggedIn { get => _triggerRequirePluggedIn; set => SetProperty(ref _triggerRequirePluggedIn, value); }
    public bool TriggerRequireExternalMonitor { get => _triggerRequireExternalMonitor; set => SetProperty(ref _triggerRequireExternalMonitor, value); }
    public AudioTriggerMode TriggerAudioMode
    {
        get => _triggerAudioMode;
        set { if (SetProperty(ref _triggerAudioMode, value)) OnPropertyChanged(nameof(SelectedTriggerAudioModeOption)); }
    }
    public LocalizedOption<AudioTriggerMode>? SelectedTriggerAudioModeOption
    {
        get => AudioTriggerModes.FirstOrDefault(x => x.Value == TriggerAudioMode);
        set { if (value is not null) TriggerAudioMode = value.Value; }
    }
    public bool TriggerSessionLocked { get => _triggerSessionLocked; set => SetProperty(ref _triggerSessionLocked, value); }
    public string TriggerWatchedFolderPath { get => _triggerWatchedFolderPath; set => SetProperty(ref _triggerWatchedFolderPath, value); }
    public string TriggerWatchedFileExtension { get => _triggerWatchedFileExtension; set => SetProperty(ref _triggerWatchedFileExtension, value); }
    public MediaDeviceKind TriggerMediaKind
    {
        get => _triggerMediaKind;
        set { if (SetProperty(ref _triggerMediaKind, value)) OnPropertyChanged(nameof(SelectedTriggerMediaKindOption)); }
    }
    public LocalizedOption<MediaDeviceKind>? SelectedTriggerMediaKindOption
    {
        get => MediaDeviceKinds.FirstOrDefault(x => x.Value == TriggerMediaKind);
        set { if (value is not null) TriggerMediaKind = value.Value; }
    }
    public bool TriggerMediaExpectActive { get => _triggerMediaExpectActive; set => SetProperty(ref _triggerMediaExpectActive, value); }
    public ContextProfile? SelectedTriggerContextProfile { get => _selectedTriggerContextProfile; set => SetProperty(ref _selectedTriggerContextProfile, value); }

    // Condition properties & visibility
    public ConditionType NewConditionType
    {
        get => _newConditionType;
        set
        {
            if (SetProperty(ref _newConditionType, value))
            {
                OnPropertyChanged(nameof(SelectedConditionOption));
                OnPropertyChanged(nameof(IsConditionTimeRange));
                OnPropertyChanged(nameof(IsConditionDaysOfWeek));
                OnPropertyChanged(nameof(IsConditionProcess));
                OnPropertyChanged(nameof(IsConditionAnyProcess));
                OnPropertyChanged(nameof(IsConditionTabMatching));
                OnPropertyChanged(nameof(IsConditionIdle));
                OnPropertyChanged(nameof(IsConditionMinMinutes));
                OnPropertyChanged(nameof(IsConditionDailyMinutes));
                OnPropertyChanged(nameof(IsConditionVariable));
                OnPropertyChanged(nameof(IsConditionLastStep));
                OnPropertyChanged(nameof(IsConditionContextProfile));
                OnPropertyChanged(nameof(IsConditionWifi));
                OnPropertyChanged(nameof(IsConditionBattery));
                OnPropertyChanged(nameof(IsConditionMedia));
                OnPropertyChanged(nameof(IsConditionPlugin));
            }
        }
    }

    public LocalizedOption<ConditionType>? SelectedConditionOption
    {
        get => ConditionTypes.FirstOrDefault(x => x.Value == NewConditionType);
        set { if (value is not null) NewConditionType = value.Value; }
    }

    public bool IsConditionTimeRange => NewConditionType == ConditionType.TimeRange;
    public bool IsConditionDaysOfWeek => NewConditionType == ConditionType.DaysOfWeek;
    public bool IsConditionProcess => NewConditionType is ConditionType.ApplicationRunning
        or ConditionType.ApplicationFocused
        or ConditionType.AnyProcessRunning
        or ConditionType.WindowTitleMatches
        or ConditionType.TabOpenAnywhere;
    public bool IsConditionAnyProcess => NewConditionType == ConditionType.AnyProcessRunning;
    public bool IsConditionTabMatching => NewConditionType is ConditionType.WindowTitleMatches
        or ConditionType.TabUniqueIdActive
        or ConditionType.TabOpenAnywhere;
    public bool IsConditionIdle => NewConditionType == ConditionType.IdleState;
    public bool IsConditionMinMinutes => NewConditionType is ConditionType.ContinuousActivityMinutes or ConditionType.DailyActiveMinutes;
    public bool IsConditionDailyMinutes => NewConditionType == ConditionType.DailyActiveMinutes;
    public bool IsConditionVariable => NewConditionType == ConditionType.VariableMatches;
    public bool IsConditionLastStep => NewConditionType == ConditionType.LastStepSucceeded;
    public bool IsConditionContextProfile => NewConditionType == ConditionType.ContextProfileActive;
    public bool IsConditionWifi => NewConditionType == ConditionType.WifiSsidMatches;
    public bool IsConditionBattery => NewConditionType == ConditionType.BatteryOrPowerState;
    public bool IsConditionMedia => NewConditionType == ConditionType.CameraOrMicActive;
    public bool IsConditionPlugin => NewConditionType == ConditionType.PluginCondition;

    public bool NewConditionNegate { get => _newConditionNegate; set => SetProperty(ref _newConditionNegate, value); }
    public string NewConditionStartTime { get => _newConditionStartTime; set => SetProperty(ref _newConditionStartTime, value); }
    public string NewConditionEndTime { get => _newConditionEndTime; set => SetProperty(ref _newConditionEndTime, value); }
    public string NewConditionProcess { get => _newConditionProcess; set => SetProperty(ref _newConditionProcess, value); }
    public string NewConditionWindowTitle { get => _newConditionWindowTitle; set => SetProperty(ref _newConditionWindowTitle, value); }
    public string NewConditionTabId { get => _newConditionTabId; set => SetProperty(ref _newConditionTabId, value); }

    public TitleMatchMode NewConditionTitleMatchMode
    {
        get => _newConditionTitleMatchMode;
        set
        {
            if (SetProperty(ref _newConditionTitleMatchMode, value))
            {
                OnPropertyChanged(nameof(SelectedConditionTitleMatchOption));
            }
        }
    }

    public LocalizedOption<TitleMatchMode>? SelectedConditionTitleMatchOption
    {
        get => TitleMatchModes.FirstOrDefault(x => x.Value == NewConditionTitleMatchMode);
        set { if (value is not null) NewConditionTitleMatchMode = value.Value; }
    }

    public bool NewConditionExpectedIdle { get => _newConditionExpectedIdle; set => SetProperty(ref _newConditionExpectedIdle, value); }
    public int NewConditionMinMinutes { get => _newConditionMinMinutes; set => SetProperty(ref _newConditionMinMinutes, value); }
    public bool NewConditionMatchAtLeast { get => _newConditionMatchAtLeast; set => SetProperty(ref _newConditionMatchAtLeast, value); }
    public VariableScope NewConditionVarScope
    {
        get => _newConditionVarScope;
        set { if (SetProperty(ref _newConditionVarScope, value)) OnPropertyChanged(nameof(SelectedConditionVarScopeOption)); }
    }
    public LocalizedOption<VariableScope>? SelectedConditionVarScopeOption
    {
        get => VariableScopes.FirstOrDefault(x => x.Value == NewConditionVarScope);
        set { if (value is not null) NewConditionVarScope = value.Value; }
    }
    public string NewConditionVarKey { get => _newConditionVarKey; set => SetProperty(ref _newConditionVarKey, value); }
    public VariableCompareOperator NewConditionVarOperator
    {
        get => _newConditionVarOperator;
        set { if (SetProperty(ref _newConditionVarOperator, value)) OnPropertyChanged(nameof(SelectedConditionVarOperatorOption)); }
    }
    public LocalizedOption<VariableCompareOperator>? SelectedConditionVarOperatorOption
    {
        get => VariableCompareOperators.FirstOrDefault(x => x.Value == NewConditionVarOperator);
        set { if (value is not null) NewConditionVarOperator = value.Value; }
    }
    public string NewConditionVarExpectedValue { get => _newConditionVarExpectedValue; set => SetProperty(ref _newConditionVarExpectedValue, value); }
    public string NewConditionStepIdFilter { get => _newConditionStepIdFilter; set => SetProperty(ref _newConditionStepIdFilter, value); }

    public bool CondMon { get => _condMon; set => SetProperty(ref _condMon, value); }
    public bool CondTue { get => _condTue; set => SetProperty(ref _condTue, value); }
    public bool CondWed { get => _condWed; set => SetProperty(ref _condWed, value); }
    public bool CondThu { get => _condThu; set => SetProperty(ref _condThu, value); }
    public bool CondFri { get => _condFri; set => SetProperty(ref _condFri, value); }
    public bool CondSat { get => _condSat; set => SetProperty(ref _condSat, value); }
    public bool CondSun { get => _condSun; set => SetProperty(ref _condSun, value); }
    public ContextProfile? SelectedConditionContextProfile { get => _selectedConditionContextProfile; set => SetProperty(ref _selectedConditionContextProfile, value); }
    public string NewConditionWifiSsid { get => _newConditionWifiSsid; set => SetProperty(ref _newConditionWifiSsid, value); }
    public int NewConditionBatteryPercent { get => _newConditionBatteryPercent; set => SetProperty(ref _newConditionBatteryPercent, value); }
    public bool NewConditionExpectPluggedIn { get => _newConditionExpectPluggedIn; set => SetProperty(ref _newConditionExpectPluggedIn, value); }
    public MediaDeviceKind NewConditionMediaKind
    {
        get => _newConditionMediaKind;
        set { if (SetProperty(ref _newConditionMediaKind, value)) OnPropertyChanged(nameof(SelectedConditionMediaKindOption)); }
    }
    public LocalizedOption<MediaDeviceKind>? SelectedConditionMediaKindOption
    {
        get => MediaDeviceKinds.FirstOrDefault(x => x.Value == NewConditionMediaKind);
        set { if (value is not null) NewConditionMediaKind = value.Value; }
    }

    // Action properties & visibility
    public ActionType NewActionType
    {
        get => _newActionType;
        set
        {
            if (SetProperty(ref _newActionType, value))
            {
                OnPropertyChanged(nameof(SelectedActionOption));
                OnPropertyChanged(nameof(IsActionApp));
                OnPropertyChanged(nameof(IsActionCloseApp));
                OnPropertyChanged(nameof(IsActionWindowControl));
                OnPropertyChanged(nameof(IsActionAllowForceOption));
                OnPropertyChanged(nameof(IsActionFolder));
                OnPropertyChanged(nameof(IsActionUrl));
                OnPropertyChanged(nameof(IsActionNotification));
                OnPropertyChanged(nameof(IsActionDelay));
                OnPropertyChanged(nameof(IsActionCustomCommand));
                OnPropertyChanged(nameof(IsActionClipboard));
                OnPropertyChanged(nameof(IsActionWriteNote));
                OnPropertyChanged(nameof(IsActionPlaySound));
                OnPropertyChanged(nameof(IsActionTriggerRule));
                OnPropertyChanged(nameof(IsActionVariable));
                OnPropertyChanged(nameof(IsActionResetDaily));
                OnPropertyChanged(nameof(IsActionVolume));
                OnPropertyChanged(nameof(IsActionBrightness));
                OnPropertyChanged(nameof(IsActionPowerPlan));
                OnPropertyChanged(nameof(IsActionFocusAssist));
                OnPropertyChanged(nameof(IsActionVirtualDesktop));
                OnPropertyChanged(nameof(IsActionMonitorIndex));
                OnPropertyChanged(nameof(IsActionWindowLayout));
                OnPropertyChanged(nameof(IsActionFileTransfer));
                OnPropertyChanged(nameof(IsActionRenameFile));
                OnPropertyChanged(nameof(IsActionCleanTemp));
                OnPropertyChanged(nameof(IsActionVpn));
                OnPropertyChanged(nameof(IsActionSiteBlock));
                OnPropertyChanged(nameof(IsActionWebhook));
                OnPropertyChanged(nameof(IsActionEmail));
                OnPropertyChanged(nameof(IsActionCalendar));
                OnPropertyChanged(nameof(IsActionDailyJournal));
                OnPropertyChanged(nameof(IsActionSwitchProfile));
                OnPropertyChanged(nameof(IsActionPlugin));
                OnPropertyChanged(nameof(IsActionSimpleNoParam));
            }
        }
    }

    public LocalizedOption<ActionType>? SelectedActionOption
    {
        get => ActionTypes.FirstOrDefault(x => x.Value == NewActionType);
        set { if (value is not null) NewActionType = value.Value; }
    }

    public bool IsActionApp => NewActionType is ActionType.OpenApplication or ActionType.CloseApplication;
    public bool IsActionCloseApp => NewActionType == ActionType.CloseApplication;
    public bool IsActionWindowControl => NewActionType is ActionType.FocusWindow
        or ActionType.MinimizeWindow
        or ActionType.MaximizeWindow
        or ActionType.CloseWindowByTitle
        or ActionType.MoveWindowToMonitor
        or ActionType.ToggleWindowAlwaysOnTop
        or ActionType.ResizeWindowByProfile
        or ActionType.CaptureWindowScreenshot;
    public bool IsActionAllowForceOption => NewActionType is ActionType.CloseApplication or ActionType.CloseWindowByTitle;
    public bool IsActionFolder => NewActionType is ActionType.OpenFolder
        or ActionType.OrganizeFolderByRules
        or ActionType.CreateDailyFolder
        or ActionType.CleanTempFiles
        or ActionType.CaptureWindowScreenshot;
    public bool IsActionUrl => NewActionType == ActionType.OpenUrl;
    public bool IsActionNotification => NewActionType == ActionType.ShowNotification;
    public bool IsActionDelay => NewActionType == ActionType.WaitDelay;
    public bool IsActionCustomCommand => NewActionType == ActionType.CustomCommand;
    public bool IsActionClipboard => NewActionType == ActionType.CopyToClipboard;
    public bool IsActionWriteNote => NewActionType == ActionType.WriteNoteToFile;
    public bool IsActionPlaySound => NewActionType == ActionType.PlaySystemSound;
    public bool IsActionTriggerRule => NewActionType == ActionType.TriggerRule;
    public bool IsActionVariable => NewActionType is ActionType.SetVariable or ActionType.IncrementCounter;
    public bool IsActionResetDaily => NewActionType == ActionType.ResetDailyState;
    public bool IsActionVolume => NewActionType == ActionType.SetSystemVolume;
    public bool IsActionBrightness => NewActionType == ActionType.SetScreenBrightness;
    public bool IsActionPowerPlan => NewActionType == ActionType.SetPowerPlan;
    public bool IsActionFocusAssist => NewActionType == ActionType.SetFocusAssistMode;
    public bool IsActionVirtualDesktop => NewActionType == ActionType.SwitchVirtualDesktop;
    public bool IsActionMonitorIndex => NewActionType == ActionType.MoveWindowToMonitor;
    public bool IsActionWindowLayout => NewActionType == ActionType.ResizeWindowByProfile;
    public bool IsActionFileTransfer => NewActionType is ActionType.MoveFile or ActionType.CopyFile;
    public bool IsActionRenameFile => NewActionType == ActionType.RenameFile;
    public bool IsActionCleanTemp => NewActionType == ActionType.CleanTempFiles;
    public bool IsActionVpn => NewActionType == ActionType.ManageVpnConnection;
    public bool IsActionSiteBlock => NewActionType == ActionType.BlockSiteTemporarily;
    public bool IsActionWebhook => NewActionType == ActionType.SendWebhook;
    public bool IsActionEmail => NewActionType == ActionType.SendEmailSummary;
    public bool IsActionCalendar => NewActionType == ActionType.WriteCalendarEvent;
    public bool IsActionDailyJournal => NewActionType == ActionType.WriteDailyJournalTemplate;
    public bool IsActionSwitchProfile => NewActionType == ActionType.SwitchContextProfile;
    public bool IsActionPlugin => NewActionType == ActionType.PluginAction;
    public bool IsActionSimpleNoParam => NewActionType is ActionType.LockWorkstation
        or ActionType.SuspendSystem
        or ActionType.ArrangeWindowsGrid
        or ActionType.CopyDailyStatsToClipboard;

    public string NewActionStepId { get => _newActionStepId; set => SetProperty(ref _newActionStepId, value); }
    public string NewActionExecutable { get => _newActionExecutable; set => SetProperty(ref _newActionExecutable, value); }
    public string NewActionArguments { get => _newActionArguments; set => SetProperty(ref _newActionArguments, value); }
    public bool NewActionAllowForceKill { get => _newActionAllowForceKill; set => SetProperty(ref _newActionAllowForceKill, value); }
    public string NewActionFolderPath { get => _newActionFolderPath; set => SetProperty(ref _newActionFolderPath, value); }
    public string NewActionUrl { get => _newActionUrl; set => SetProperty(ref _newActionUrl, value); }
    public string NewActionNotificationTitle { get => _newActionNotificationTitle; set => SetProperty(ref _newActionNotificationTitle, value); }
    public string NewActionNotificationMessage { get => _newActionNotificationMessage; set => SetProperty(ref _newActionNotificationMessage, value); }
    public int NewActionDelaySeconds { get => _newActionDelaySeconds; set => SetProperty(ref _newActionDelaySeconds, value); }
    public string NewActionCommandText { get => _newActionCommandText; set => SetProperty(ref _newActionCommandText, value); }
    public string NewActionWorkingDir { get => _newActionWorkingDir; set => SetProperty(ref _newActionWorkingDir, value); }
    public bool NewActionRequireConfirmation { get => _newActionRequireConfirmation; set => SetProperty(ref _newActionRequireConfirmation, value); }
    public string NewActionWindowTitle { get => _newActionWindowTitle; set => SetProperty(ref _newActionWindowTitle, value); }
    public string NewActionTabId { get => _newActionTabId; set => SetProperty(ref _newActionTabId, value); }

    public TitleMatchMode NewActionTitleMatchMode
    {
        get => _newActionTitleMatchMode;
        set
        {
            if (SetProperty(ref _newActionTitleMatchMode, value))
            {
                OnPropertyChanged(nameof(SelectedActionTitleMatchOption));
            }
        }
    }

    public LocalizedOption<TitleMatchMode>? SelectedActionTitleMatchOption
    {
        get => TitleMatchModes.FirstOrDefault(x => x.Value == NewActionTitleMatchMode);
        set { if (value is not null) NewActionTitleMatchMode = value.Value; }
    }

    public string NewActionClipboardText { get => _newActionClipboardText; set => SetProperty(ref _newActionClipboardText, value); }
    public string NewActionNoteFileName { get => _newActionNoteFileName; set => SetProperty(ref _newActionNoteFileName, value); }
    public string NewActionNoteContent { get => _newActionNoteContent; set => SetProperty(ref _newActionNoteContent, value); }
    public RuleTargetOption? SelectedTargetRule { get => _selectedTargetRule; set => SetProperty(ref _selectedTargetRule, value); }

    public VariableScope NewActionVarScope
    {
        get => _newActionVarScope;
        set { if (SetProperty(ref _newActionVarScope, value)) OnPropertyChanged(nameof(SelectedActionVarScopeOption)); }
    }
    public LocalizedOption<VariableScope>? SelectedActionVarScopeOption
    {
        get => VariableScopes.FirstOrDefault(x => x.Value == NewActionVarScope);
        set { if (value is not null) NewActionVarScope = value.Value; }
    }
    public string NewActionVarKey { get => _newActionVarKey; set => SetProperty(ref _newActionVarKey, value); }
    public VariableDataType NewActionVarDataType
    {
        get => _newActionVarDataType;
        set { if (SetProperty(ref _newActionVarDataType, value)) OnPropertyChanged(nameof(SelectedActionVarDataTypeOption)); }
    }
    public LocalizedOption<VariableDataType>? SelectedActionVarDataTypeOption
    {
        get => VariableDataTypes.FirstOrDefault(x => x.Value == NewActionVarDataType);
        set { if (value is not null) NewActionVarDataType = value.Value; }
    }
    public VariableOperation NewActionVarOperation
    {
        get => _newActionVarOperation;
        set { if (SetProperty(ref _newActionVarOperation, value)) OnPropertyChanged(nameof(SelectedActionVarOperationOption)); }
    }
    public LocalizedOption<VariableOperation>? SelectedActionVarOperationOption
    {
        get => VariableOperations.FirstOrDefault(x => x.Value == NewActionVarOperation);
        set { if (value is not null) NewActionVarOperation = value.Value; }
    }
    public string NewActionVarValue { get => _newActionVarValue; set => SetProperty(ref _newActionVarValue, value); }

    public int NewActionVolumePercent { get => _newActionVolumePercent; set => SetProperty(ref _newActionVolumePercent, value); }
    public bool NewActionVolumeMute { get => _newActionVolumeMute; set => SetProperty(ref _newActionVolumeMute, value); }
    public int NewActionBrightnessPercent { get => _newActionBrightnessPercent; set => SetProperty(ref _newActionBrightnessPercent, value); }
    public PowerPlanMode NewActionPowerPlan
    {
        get => _newActionPowerPlan;
        set { if (SetProperty(ref _newActionPowerPlan, value)) OnPropertyChanged(nameof(SelectedActionPowerPlanOption)); }
    }
    public LocalizedOption<PowerPlanMode>? SelectedActionPowerPlanOption
    {
        get => PowerPlanModes.FirstOrDefault(x => x.Value == NewActionPowerPlan);
        set { if (value is not null) NewActionPowerPlan = value.Value; }
    }
    public bool NewActionFocusAssistEnable { get => _newActionFocusAssistEnable; set => SetProperty(ref _newActionFocusAssistEnable, value); }
    public VirtualDesktopDirection NewActionDesktopDirection
    {
        get => _newActionDesktopDirection;
        set { if (SetProperty(ref _newActionDesktopDirection, value)) OnPropertyChanged(nameof(SelectedActionDesktopDirectionOption)); }
    }
    public LocalizedOption<VirtualDesktopDirection>? SelectedActionDesktopDirectionOption
    {
        get => VirtualDesktopDirections.FirstOrDefault(x => x.Value == NewActionDesktopDirection);
        set { if (value is not null) NewActionDesktopDirection = value.Value; }
    }
    public WindowLayoutPreset NewActionWindowLayout
    {
        get => _newActionWindowLayout;
        set { if (SetProperty(ref _newActionWindowLayout, value)) OnPropertyChanged(nameof(SelectedActionWindowLayoutOption)); }
    }
    public LocalizedOption<WindowLayoutPreset>? SelectedActionWindowLayoutOption
    {
        get => WindowLayoutPresets.FirstOrDefault(x => x.Value == NewActionWindowLayout);
        set { if (value is not null) NewActionWindowLayout = value.Value; }
    }
    public int NewActionMonitorIndex { get => _newActionMonitorIndex; set => SetProperty(ref _newActionMonitorIndex, value); }
    public string NewActionSourceFilePath { get => _newActionSourceFilePath; set => SetProperty(ref _newActionSourceFilePath, value); }
    public string NewActionDestinationPath { get => _newActionDestinationPath; set => SetProperty(ref _newActionDestinationPath, value); }
    public string NewActionRenamePattern { get => _newActionRenamePattern; set => SetProperty(ref _newActionRenamePattern, value); }
    public int NewActionCleanMaxAgeHours { get => _newActionCleanMaxAgeHours; set => SetProperty(ref _newActionCleanMaxAgeHours, value); }
    public string NewActionVpnName { get => _newActionVpnName; set => SetProperty(ref _newActionVpnName, value); }
    public bool NewActionVpnDisconnect { get => _newActionVpnDisconnect; set => SetProperty(ref _newActionVpnDisconnect, value); }
    public string NewActionBlockedDomains { get => _newActionBlockedDomains; set => SetProperty(ref _newActionBlockedDomains, value); }
    public int NewActionBlockDurationMinutes { get => _newActionBlockDurationMinutes; set => SetProperty(ref _newActionBlockDurationMinutes, value); }
    public NetworkBlockAction NewActionNetworkBlockAction
    {
        get => _newActionNetworkBlockAction;
        set { if (SetProperty(ref _newActionNetworkBlockAction, value)) OnPropertyChanged(nameof(SelectedActionNetworkBlockOption)); }
    }
    public LocalizedOption<NetworkBlockAction>? SelectedActionNetworkBlockOption
    {
        get => NetworkBlockActions.FirstOrDefault(x => x.Value == NewActionNetworkBlockAction);
        set { if (value is not null) NewActionNetworkBlockAction = value.Value; }
    }
    public string NewActionWebhookUrl { get => _newActionWebhookUrl; set => SetProperty(ref _newActionWebhookUrl, value); }
    public string NewActionWebhookPayload { get => _newActionWebhookPayload; set => SetProperty(ref _newActionWebhookPayload, value); }
    public string NewActionEmailRecipient { get => _newActionEmailRecipient; set => SetProperty(ref _newActionEmailRecipient, value); }
    public string NewActionEmailSubject { get => _newActionEmailSubject; set => SetProperty(ref _newActionEmailSubject, value); }
    public string NewActionEmailBody { get => _newActionEmailBody; set => SetProperty(ref _newActionEmailBody, value); }
    public string NewActionCalendarTitle { get => _newActionCalendarTitle; set => SetProperty(ref _newActionCalendarTitle, value); }
    public int NewActionCalendarDurationMinutes { get => _newActionCalendarDurationMinutes; set => SetProperty(ref _newActionCalendarDurationMinutes, value); }
    public ContextProfile? SelectedActionContextProfile { get => _selectedActionContextProfile; set => SetProperty(ref _selectedActionContextProfile, value); }

    // Flow Builder properties
    public FlowStepType NewFlowStepType
    {
        get => _newFlowStepType;
        set
        {
            if (SetProperty(ref _newFlowStepType, value))
            {
                OnPropertyChanged(nameof(SelectedFlowStepTypeOption));
                OnPropertyChanged(nameof(IsFlowActionStep));
                OnPropertyChanged(nameof(IsFlowConditionStep));
                OnPropertyChanged(nameof(IsFlowLoopStep));
                OnPropertyChanged(nameof(IsFlowWaitStep));
                OnPropertyChanged(nameof(IsFlowParallelStep));
            }
        }
    }

    public LocalizedOption<FlowStepType>? SelectedFlowStepTypeOption
    {
        get => FlowStepTypes.FirstOrDefault(x => x.Value == NewFlowStepType);
        set { if (value is not null) NewFlowStepType = value.Value; }
    }

    public bool IsFlowActionStep => NewFlowStepType == FlowStepType.Action;
    public bool IsFlowConditionStep => NewFlowStepType is FlowStepType.IfElse or FlowStepType.LoopUntil or FlowStepType.WaitForCondition;
    public bool IsFlowLoopStep => NewFlowStepType == FlowStepType.LoopUntil;
    public bool IsFlowWaitStep => NewFlowStepType == FlowStepType.WaitForCondition;
    public bool IsFlowParallelStep => NewFlowStepType == FlowStepType.Parallel;

    public string NewFlowLabel { get => _newFlowLabel; set => SetProperty(ref _newFlowLabel, value); }
    public int NewFlowRetryCount { get => _newFlowRetryCount; set => SetProperty(ref _newFlowRetryCount, value); }
    public int NewFlowRetryDelaySeconds { get => _newFlowRetryDelaySeconds; set => SetProperty(ref _newFlowRetryDelaySeconds, value); }
    public bool NewFlowUseExponentialBackoff { get => _newFlowUseExponentialBackoff; set => SetProperty(ref _newFlowUseExponentialBackoff, value); }
    public bool NewFlowEnableFallback { get => _newFlowEnableFallback; set => SetProperty(ref _newFlowEnableFallback, value); }

    public ActionType NewFlowFallbackType
    {
        get => _newFlowFallbackType;
        set { if (SetProperty(ref _newFlowFallbackType, value)) OnPropertyChanged(nameof(SelectedFlowFallbackTypeOption)); }
    }
    public LocalizedOption<ActionType>? SelectedFlowFallbackTypeOption
    {
        get => ActionTypes.FirstOrDefault(x => x.Value == NewFlowFallbackType);
        set { if (value is not null) NewFlowFallbackType = value.Value; }
    }
    public string NewFlowFallbackTarget { get => _newFlowFallbackTarget; set => SetProperty(ref _newFlowFallbackTarget, value); }
    public string NewFlowFallbackMessage { get => _newFlowFallbackMessage; set => SetProperty(ref _newFlowFallbackMessage, value); }
    public int NewFlowMaxIterations { get => _newFlowMaxIterations; set => SetProperty(ref _newFlowMaxIterations, value); }
    public int NewFlowLoopIntervalSeconds { get => _newFlowLoopIntervalSeconds; set => SetProperty(ref _newFlowLoopIntervalSeconds, value); }
    public int NewFlowWaitTimeoutSeconds { get => _newFlowWaitTimeoutSeconds; set => SetProperty(ref _newFlowWaitTimeoutSeconds, value); }

    public ConditionMatchMode NewFlowConditionMatchMode
    {
        get => _newFlowConditionMatchMode;
        set { if (SetProperty(ref _newFlowConditionMatchMode, value)) OnPropertyChanged(nameof(SelectedFlowConditionMatchModeOption)); }
    }
    public LocalizedOption<ConditionMatchMode>? SelectedFlowConditionMatchModeOption
    {
        get => ConditionMatchModes.FirstOrDefault(x => x.Value == NewFlowConditionMatchMode);
        set { if (value is not null) NewFlowConditionMatchMode = value.Value; }
    }

    public FlowInsertTarget SelectedFlowInsertTarget
    {
        get => _selectedFlowInsertTarget;
        set { if (SetProperty(ref _selectedFlowInsertTarget, value)) OnPropertyChanged(nameof(SelectedFlowInsertTargetOption)); }
    }
    public LocalizedOption<FlowInsertTarget>? SelectedFlowInsertTargetOption
    {
        get => FlowInsertTargets.FirstOrDefault(x => x.Value == SelectedFlowInsertTarget);
        set { if (value is not null) SelectedFlowInsertTarget = value.Value; }
    }

    public FlowTreeDisplayItem? SelectedFlowDisplayItem
    {
        get => _selectedFlowDisplayItem;
        set => SetProperty(ref _selectedFlowDisplayItem, value);
    }

    public bool HasFlowSteps => RootFlowSteps.Count > 0;
    public bool HasSimulatorService => _simulatorService is not null;
    public bool HasApprovedPlugins => ApprovedPlugins.Count > 0;

    public bool IsVisualFlowMode
    {
        get => _isVisualFlowMode;
        set
        {
            if (SetProperty(ref _isVisualFlowMode, value))
            {
                OnPropertyChanged(nameof(IsClassicEditorMode));
                if (value)
                {
                    SyncFlowDesigner();
                }
            }
        }
    }

    public bool IsClassicEditorMode => !IsVisualFlowMode;
    public string NlpPrompt { get => _nlpPrompt; set => SetProperty(ref _nlpPrompt, value); }
    public string NlpFeedbackText { get => _nlpFeedbackText; private set => SetProperty(ref _nlpFeedbackText, value); }
    public bool IsNlpGenerating { get => _isNlpGenerating; private set => SetProperty(ref _isNlpGenerating, value); }

    public PluginStateRecord? SelectedTriggerPlugin
    {
        get => _selectedTriggerPlugin;
        set
        {
            if (SetProperty(ref _selectedTriggerPlugin, value))
            {
                AvailableTriggerPluginComponents.Clear();
                if (value is not null)
                {
                    foreach (var t in value.Manifest.Triggers) AvailableTriggerPluginComponents.Add(t);
                }
                SelectedTriggerPluginComponent = AvailableTriggerPluginComponents.FirstOrDefault();
            }
        }
    }

    public PluginComponentSpec? SelectedTriggerPluginComponent
    {
        get => _selectedTriggerPluginComponent;
        set => SetProperty(ref _selectedTriggerPluginComponent, value);
    }

    public string TriggerPluginParamsText { get => _triggerPluginParamsText; set => SetProperty(ref _triggerPluginParamsText, value); }

    public PluginStateRecord? SelectedConditionPlugin
    {
        get => _selectedConditionPlugin;
        set
        {
            if (SetProperty(ref _selectedConditionPlugin, value))
            {
                AvailableConditionPluginComponents.Clear();
                if (value is not null)
                {
                    foreach (var c in value.Manifest.Conditions) AvailableConditionPluginComponents.Add(c);
                }
                SelectedConditionPluginComponent = AvailableConditionPluginComponents.FirstOrDefault();
            }
        }
    }

    public PluginComponentSpec? SelectedConditionPluginComponent
    {
        get => _selectedConditionPluginComponent;
        set => SetProperty(ref _selectedConditionPluginComponent, value);
    }

    public string NewConditionPluginParamsText { get => _newConditionPluginParamsText; set => SetProperty(ref _newConditionPluginParamsText, value); }

    public PluginStateRecord? SelectedActionPlugin
    {
        get => _selectedActionPlugin;
        set
        {
            if (SetProperty(ref _selectedActionPlugin, value))
            {
                AvailableActionPluginComponents.Clear();
                if (value is not null)
                {
                    foreach (var a in value.Manifest.Actions) AvailableActionPluginComponents.Add(a);
                }
                SelectedActionPluginComponent = AvailableActionPluginComponents.FirstOrDefault();
            }
        }
    }

    public PluginComponentSpec? SelectedActionPluginComponent
    {
        get => _selectedActionPluginComponent;
        set => SetProperty(ref _selectedActionPluginComponent, value);
    }

    public string NewActionPluginParamsText { get => _newActionPluginParamsText; set => SetProperty(ref _newActionPluginParamsText, value); }

    public RuleNarrativeReport LiveNarrative { get => _liveNarrative; private set => SetProperty(ref _liveNarrative, value); }
    public RuleLiveValidationSummary LiveValidation { get => _liveValidation; private set => SetProperty(ref _liveValidation, value); }
    public string LiveSecurityRiskDisplay => LocalizationManager.Format(
        "Ed_PreviewSecurityRiskFormat",
        LocalizationManager.GetEnumLabel(LiveValidation.HighestRiskLevel));
    public bool HasFinallySentence => !string.IsNullOrWhiteSpace(LiveNarrative.FinallySentence);

    public ICommand RefreshOpenWindowsCommand { get; }
    public ICommand ApplySelectedTabToTriggerCommand { get; }
    public ICommand ApplySelectedTabToConditionCommand { get; }
    public ICommand ApplySelectedTabToActionCommand { get; }
    public ICommand AddConditionCommand { get; }
    public ICommand AddConditionToFlowStepCommand { get; }
    public ICommand RemoveStagedFlowConditionCommand { get; }
    public ICommand RemoveConditionCommand { get; }
    public ICommand AddActionCommand { get; }
    public ICommand AddFinallyActionCommand { get; }
    public ICommand RemoveActionCommand { get; }
    public ICommand RemoveFinallyActionCommand { get; }
    public ICommand MoveActionUpCommand { get; }
    public ICommand MoveActionDownCommand { get; }
    public ICommand AddFlowStepCommand { get; }
    public ICommand RemoveFlowStepCommand { get; }
    public ICommand ConvertActionsToFlowCommand { get; }
    public ICommand ClearFlowCommand { get; }
    public ICommand SwitchEditorModeCommand { get; }
    public ICommand GenerateFromNlpCommand { get; }
    public ICommand DryRunSimulateCommand { get; }
    public ICommand RefreshLiveDiagnosticsCommand { get; }
    public ICommand RefreshLivePreviewCommand { get; }
    public ICommand SaveCommand { get; }
    public ICommand CancelCommand { get; }

    public RuleEditorViewModel(
        AutomationRule rule,
        SecurityGuard securityGuard,
        IWindowDetector? windowDetector = null,
        IReadOnlyList<AutomationRule>? existingRules = null,
        IReadOnlyList<ContextProfile>? existingProfiles = null,
        IRuleDiagnosticsService? diagnosticsService = null,
        IRuleSimulatorService? simulatorService = null,
        INaturalLanguageRuleParser? nlpParser = null,
        IPluginService? pluginService = null)
    {
        _sourceRule = rule;
        _securityGuard = securityGuard;
        _windowDetector = windowDetector;
        _existingRules = existingRules ?? Array.Empty<AutomationRule>();
        _existingProfiles = existingProfiles ?? Array.Empty<ContextProfile>();
        _diagnosticsService = diagnosticsService ?? new RuleDiagnosticsService(securityGuard);
        _simulatorService = simulatorService;
        _nlpParser = nlpParser;
        _pluginService = pluginService;

        FlowDesigner = new VisualFlowDesignerViewModel(
            notifyStructureChanged: () =>
            {
                RebuildFlowTreePreview();
                SyncFlowDesigner();
            },
            buildRuleSnapshot: BuildRule,
            buildCurrentActionTemplate: () => TryBuildActionFromFields(0),
            getStagedOrRuleConditions: () => StagedFlowConditions.Count > 0 ? StagedFlowConditions.ToList() : Conditions.ToList(),
            diagnosticsService: _diagnosticsService,
            existingRules: _existingRules);

        TriggerTypes = Enum.GetValues<TriggerType>()
            .Select(v => new LocalizedOption<TriggerType>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        Recurrences = Enum.GetValues<ScheduleRecurrence>()
            .Select(v => new LocalizedOption<ScheduleRecurrence>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        ConditionTypes = Enum.GetValues<ConditionType>()
            .Select(v => new LocalizedOption<ConditionType>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        ActionTypes = Enum.GetValues<ActionType>()
            .Select(v => new LocalizedOption<ActionType>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        TitleMatchModes = Enum.GetValues<TitleMatchMode>()
            .Select(v => new LocalizedOption<TitleMatchMode>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        ConditionMatchModes = Enum.GetValues<ConditionMatchMode>()
            .Select(v => new LocalizedOption<ConditionMatchMode>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        VariableScopes = Enum.GetValues<VariableScope>()
            .Select(v => new LocalizedOption<VariableScope>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        VariableDataTypes = Enum.GetValues<VariableDataType>()
            .Select(v => new LocalizedOption<VariableDataType>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        VariableOperations = Enum.GetValues<VariableOperation>()
            .Select(v => new LocalizedOption<VariableOperation>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        VariableCompareOperators = Enum.GetValues<VariableCompareOperator>()
            .Select(v => new LocalizedOption<VariableCompareOperator>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        FlowStepTypes = Enum.GetValues<FlowStepType>()
            .Select(v => new LocalizedOption<FlowStepType>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        FlowInsertTargets = new List<LocalizedOption<FlowInsertTarget>>
        {
            new(FlowInsertTarget.Root, LocalizationManager.Get("Ed_FlowTargetRoot")),
            new(FlowInsertTarget.SelectedThenOrLoopBody, LocalizationManager.Get("Ed_FlowTargetThen")),
            new(FlowInsertTarget.SelectedElse, LocalizationManager.Get("Ed_FlowTargetElse")),
            new(FlowInsertTarget.SelectedParallelNewBranch, LocalizationManager.Get("Ed_FlowTargetParallel"))
        };
        WifiTriggerModes = Enum.GetValues<WifiTriggerMode>()
            .Select(v => new LocalizedOption<WifiTriggerMode>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        AudioTriggerModes = Enum.GetValues<AudioTriggerMode>()
            .Select(v => new LocalizedOption<AudioTriggerMode>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        MediaDeviceKinds = Enum.GetValues<MediaDeviceKind>()
            .Select(v => new LocalizedOption<MediaDeviceKind>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        PowerPlanModes = Enum.GetValues<PowerPlanMode>()
            .Select(v => new LocalizedOption<PowerPlanMode>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        WindowLayoutPresets = Enum.GetValues<WindowLayoutPreset>()
            .Select(v => new LocalizedOption<WindowLayoutPreset>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        VirtualDesktopDirections = Enum.GetValues<VirtualDesktopDirection>()
            .Select(v => new LocalizedOption<VirtualDesktopDirection>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();
        NetworkBlockActions = Enum.GetValues<NetworkBlockAction>()
            .Select(v => new LocalizedOption<NetworkBlockAction>(v, LocalizationManager.GetEnumLabel(v)))
            .ToList();

        foreach (var r in _existingRules.Where(x => x.Id != rule.Id))
        {
            AvailableTargetRules.Add(new RuleTargetOption(r.Id, r.Name));
        }
        _selectedTargetRule = AvailableTargetRules.FirstOrDefault();

        foreach (var p in _existingProfiles)
        {
            AvailableContextProfiles.Add(p);
        }
        _selectedTriggerContextProfile = AvailableContextProfiles.FirstOrDefault();
        _selectedConditionContextProfile = AvailableContextProfiles.FirstOrDefault();
        _selectedActionContextProfile = AvailableContextProfiles.FirstOrDefault();

        if (_pluginService is not null)
        {
            foreach (var pl in _pluginService.GetApprovedPlugins())
            {
                ApprovedPlugins.Add(pl);
            }
            SelectedTriggerPlugin = ApprovedPlugins.FirstOrDefault();
            SelectedConditionPlugin = ApprovedPlugins.FirstOrDefault();
            SelectedActionPlugin = ApprovedPlugins.FirstOrDefault();
        }

        LoadFromRule(rule);
        RefreshOpenWindows();
        RefreshLivePreview();

        Conditions.CollectionChanged += (_, _) => { if (!_isLoadingRuleState) RefreshLivePreview(); };
        Actions.CollectionChanged += (_, _) => { if (!_isLoadingRuleState) RefreshLivePreview(); };
        FinallyActions.CollectionChanged += (_, _) => { if (!_isLoadingRuleState) RefreshLivePreview(); };
        PropertyChanged += (_, e) =>
        {
            if (_isLoadingRuleState) return;
            if (e.PropertyName is nameof(LiveNarrative)
                or nameof(LiveValidation)
                or nameof(LiveSecurityRiskDisplay)
                or nameof(HasFinallySentence)
                or nameof(ValidationError)
                or nameof(NlpFeedbackText)
                or nameof(IsNlpGenerating)
                or nameof(SelectedOpenWindow)
                or nameof(SelectedFlowDisplayItem))
            {
                return;
            }
            RefreshLivePreview();
        };

        RefreshOpenWindowsCommand = new RelayCommand(RefreshOpenWindows);
        ApplySelectedTabToTriggerCommand = new RelayCommand(ApplySelectedTabToTrigger);
        ApplySelectedTabToConditionCommand = new RelayCommand(ApplySelectedTabToCondition);
        ApplySelectedTabToActionCommand = new RelayCommand(ApplySelectedTabToAction);

        AddConditionCommand = new RelayCommand(AddCondition);
        AddConditionToFlowStepCommand = new RelayCommand(AddConditionToFlowStep);
        RemoveStagedFlowConditionCommand = new RelayCommand(p => { if (p is ConditionConfig c) StagedFlowConditions.Remove(c); });
        RemoveConditionCommand = new RelayCommand(p => { if (p is ConditionConfig c) { Conditions.Remove(c); SyncFlowDesigner(); } });
        AddActionCommand = new RelayCommand(() => { AddActionTo(Actions); SyncFlowDesigner(); });
        AddFinallyActionCommand = new RelayCommand(() => { AddActionTo(FinallyActions); SyncFlowDesigner(); });
        RemoveActionCommand = new RelayCommand(p => { if (p is ActionConfig a) { Actions.Remove(a); SyncFlowDesigner(); } });
        RemoveFinallyActionCommand = new RelayCommand(p => { if (p is ActionConfig a) { FinallyActions.Remove(a); SyncFlowDesigner(); } });
        MoveActionUpCommand = new RelayCommand(p => { MoveAction(p as ActionConfig, -1); SyncFlowDesigner(); });
        MoveActionDownCommand = new RelayCommand(p => { MoveAction(p as ActionConfig, 1); SyncFlowDesigner(); });
        AddFlowStepCommand = new RelayCommand(AddFlowStep);
        RemoveFlowStepCommand = new RelayCommand(p => RemoveFlowStep(p as FlowTreeDisplayItem ?? SelectedFlowDisplayItem));
        ConvertActionsToFlowCommand = new RelayCommand(ConvertActionsToFlow);
        ClearFlowCommand = new RelayCommand(() => { RootFlowSteps.Clear(); RebuildFlowTreePreview(); SyncFlowDesigner(); });
        SwitchEditorModeCommand = new RelayCommand(p => IsVisualFlowMode = string.Equals(p?.ToString(), "Visual", StringComparison.OrdinalIgnoreCase));
        GenerateFromNlpCommand = new AsyncRelayCommand(GenerateFromNlpAsync);
        DryRunSimulateCommand = new RelayCommand(OpenSimulatorDialog);
        RefreshLiveDiagnosticsCommand = new RelayCommand(() => { SyncFlowDesigner(); RefreshLivePreview(); });
        RefreshLivePreviewCommand = new RelayCommand(RefreshLivePreview);
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(this, false));
    }

    private void RefreshOpenWindows()
    {
        OpenWindows.Clear();
        if (_windowDetector is null) return;

        try
        {
            foreach (var w in _windowDetector.GetOpenWindows())
            {
                OpenWindows.Add(w);
            }
            SelectedOpenWindow = OpenWindows.FirstOrDefault();
        }
        catch
        {
        }
    }

    private void ApplySelectedTabToTrigger()
    {
        if (SelectedOpenWindow is null) return;
        TriggerTargetProcess = SelectedOpenWindow.ProcessName;
        TriggerTargetWindowTitle = TabIdentityService.NormalizeTabTitle(SelectedOpenWindow.WindowTitle);
        TriggerTargetTabId = SelectedOpenWindow.TabUniqueId;
        if (!string.IsNullOrWhiteSpace(TriggerTargetWindowTitle))
        {
            TriggerTitleMatchMode = TitleMatchMode.Contains;
        }
    }

    private void ApplySelectedTabToCondition()
    {
        if (SelectedOpenWindow is null) return;
        NewConditionProcess = SelectedOpenWindow.ProcessName;
        NewConditionWindowTitle = TabIdentityService.NormalizeTabTitle(SelectedOpenWindow.WindowTitle);
        NewConditionTabId = SelectedOpenWindow.TabUniqueId;
    }

    private void ApplySelectedTabToAction()
    {
        if (SelectedOpenWindow is null) return;
        NewActionExecutable = SelectedOpenWindow.ProcessName;
        NewActionWindowTitle = TabIdentityService.NormalizeTabTitle(SelectedOpenWindow.WindowTitle);
        NewActionTabId = SelectedOpenWindow.TabUniqueId;
    }

    private void LoadFromRule(AutomationRule rule)
    {
        _isLoadingRuleState = true;
        try
        {
            Name = rule.Name;
            Description = rule.Description;
            IsEnabled = rule.IsEnabled;
            CooldownSeconds = rule.CooldownSeconds;
            StopOnActionError = rule.StopOnActionError;
            Priority = Math.Clamp(rule.Priority, 0, 100);
            IgnoreQuietHours = rule.IgnoreQuietHours;
            BypassGlobalRateLimit = rule.BypassGlobalRateLimit;
            ConditionMatchMode = rule.ConditionMatchMode;

            SelectedTriggerType = rule.Trigger.Type;
            ScheduleTimeText = rule.Trigger.ScheduleTime.ToString(@"hh\:mm");
            SelectedRecurrence = rule.Trigger.Recurrence;
            OneTimeDate = rule.Trigger.OneTimeDateLocal ?? DateTime.Today;
            TriggerTargetProcess = rule.Trigger.TargetProcessName;
            TriggerTargetWindowTitle = rule.Trigger.TargetWindowTitle;
            TriggerTargetTabId = rule.Trigger.TargetTabId;
            TriggerTitleMatchMode = rule.Trigger.TitleMatchMode;
            TriggerThresholdMinutes = rule.Trigger.ThresholdMinutes;
            TriggerIntervalMinutes = Math.Max(1, rule.Trigger.IntervalMinutes);
            TriggerResumeIdleMinutes = rule.Trigger.MinimumIdleMinutesForResume;
            TriggerWifiMode = rule.Trigger.WifiMode;
            TriggerTargetWifiSsid = rule.Trigger.TargetWifiSsid;
            TriggerBatteryPercentThreshold = rule.Trigger.BatteryPercentThreshold;
            TriggerRequirePluggedIn = rule.Trigger.RequirePluggedIn;
            TriggerRequireExternalMonitor = rule.Trigger.RequireExternalMonitorConnected;
            TriggerAudioMode = rule.Trigger.AudioMode;
            TriggerSessionLocked = rule.Trigger.SessionLocked;
            TriggerWatchedFolderPath = rule.Trigger.WatchedFolderPath;
            TriggerWatchedFileExtension = string.IsNullOrWhiteSpace(rule.Trigger.WatchedFileExtension) ? "*" : rule.Trigger.WatchedFileExtension;
            TriggerMediaKind = rule.Trigger.MediaKind;
            TriggerMediaExpectActive = rule.Trigger.MediaExpectActive;
            SelectedTriggerContextProfile = rule.Trigger.TargetContextProfileId.HasValue
                ? AvailableContextProfiles.FirstOrDefault(p => p.Id == rule.Trigger.TargetContextProfileId.Value)
                : (!string.IsNullOrWhiteSpace(rule.Trigger.TargetContextProfileName)
                    ? AvailableContextProfiles.FirstOrDefault(p => string.Equals(p.Name, rule.Trigger.TargetContextProfileName, StringComparison.OrdinalIgnoreCase))
                    : AvailableContextProfiles.FirstOrDefault());

            if (!string.IsNullOrWhiteSpace(rule.Trigger.PluginId))
            {
                var pl = ApprovedPlugins.FirstOrDefault(p => string.Equals(p.Manifest.PluginId, rule.Trigger.PluginId, StringComparison.OrdinalIgnoreCase));
                if (pl is not null)
                {
                    SelectedTriggerPlugin = pl;
                    SelectedTriggerPluginComponent = AvailableTriggerPluginComponents.FirstOrDefault(c => string.Equals(c.ComponentId, rule.Trigger.PluginComponentId, StringComparison.OrdinalIgnoreCase));
                }
            }
            TriggerPluginParamsText = FormatKeyValuePairs(rule.Trigger.PluginParameters);

            var days = rule.Trigger.DaysOfWeek.ToHashSet();
            TrigMon = days.Contains(DayOfWeek.Monday);
            TrigTue = days.Contains(DayOfWeek.Tuesday);
            TrigWed = days.Contains(DayOfWeek.Wednesday);
            TrigThu = days.Contains(DayOfWeek.Thursday);
            TrigFri = days.Contains(DayOfWeek.Friday);
            TrigSat = days.Contains(DayOfWeek.Saturday);
            TrigSun = days.Contains(DayOfWeek.Sunday);

            Conditions.Clear();
            foreach (var c in rule.Conditions)
            {
                Conditions.Add(c.Clone());
            }

            Actions.Clear();
            foreach (var a in rule.Actions.OrderBy(x => x.Order))
            {
                Actions.Add(a.Clone());
            }

            FinallyActions.Clear();
            foreach (var f in rule.FinallyActions.OrderBy(x => x.Order))
            {
                FinallyActions.Add(f.Clone());
            }

            RootFlowSteps.Clear();
            foreach (var s in rule.FlowSteps)
            {
                RootFlowSteps.Add(s.Clone());
            }
            RebuildFlowTreePreview();
            SyncFlowDesigner();
        }
        finally
        {
            _isLoadingRuleState = false;
        }
        RefreshLivePreview();
    }

    private ConditionConfig? TryBuildConditionFromFields()
    {
        ValidationError = string.Empty;

        if (!TimeSpan.TryParseExact(NewConditionStartTime, @"hh\:mm", CultureInfo.InvariantCulture, out var start))
        {
            start = new TimeSpan(8, 0, 0);
        }
        if (!TimeSpan.TryParseExact(NewConditionEndTime, @"hh\:mm", CultureInfo.InvariantCulture, out var end))
        {
            end = new TimeSpan(20, 0, 0);
        }

        var condDays = CollectConditionDays();
        if (IsConditionDaysOfWeek && condDays.Count == 0)
        {
            ValidationError = LocalizationManager.Get("Ed_ErrSelectCondDay");
            return null;
        }

        var cond = new ConditionConfig
        {
            Type = NewConditionType,
            Negate = NewConditionNegate,
            StartTime = start,
            EndTime = end,
            DaysOfWeek = condDays,
            TargetProcessName = NewConditionProcess.Trim(),
            TargetWindowTitle = NewConditionWindowTitle.Trim(),
            TargetTabId = NewConditionTabId.Trim(),
            TitleMatchMode = NewConditionTitleMatchMode,
            ExpectedIsIdle = NewConditionExpectedIdle,
            MinimumMinutes = Math.Max(1, NewConditionMinMinutes),
            ExpectedMatchAtLeast = NewConditionMatchAtLeast,
            VariableScope = NewConditionVarScope,
            VariableKey = NewConditionVarKey.Trim(),
            VariableOperator = NewConditionVarOperator,
            VariableExpectedValue = NewConditionVarExpectedValue.Trim(),
            StepIdFilter = NewConditionStepIdFilter.Trim(),
            TargetContextProfileId = SelectedConditionContextProfile?.Id,
            TargetContextProfileName = SelectedConditionContextProfile?.Name ?? string.Empty,
            TargetWifiSsid = NewConditionWifiSsid.Trim(),
            BatteryPercentThreshold = Math.Clamp(NewConditionBatteryPercent, 5, 95),
            ExpectPluggedIn = NewConditionExpectPluggedIn,
            MediaKind = NewConditionMediaKind,
            PluginId = SelectedConditionPlugin?.Manifest.PluginId ?? string.Empty,
            PluginComponentId = SelectedConditionPluginComponent?.ComponentId ?? string.Empty,
            PluginParameters = ParseKeyValuePairs(NewConditionPluginParamsText)
        };

        if (NewConditionType is ConditionType.ApplicationRunning or ConditionType.ApplicationFocused or ConditionType.AnyProcessRunning
            && string.IsNullOrWhiteSpace(cond.TargetProcessName))
        {
            ValidationError = LocalizationManager.Get("Ed_ErrSelectCondProc");
            return null;
        }

        if (NewConditionType is ConditionType.WindowTitleMatches or ConditionType.TabUniqueIdActive or ConditionType.TabOpenAnywhere
            && string.IsNullOrWhiteSpace(cond.TargetWindowTitle)
            && string.IsNullOrWhiteSpace(cond.TargetTabId)
            && string.IsNullOrWhiteSpace(cond.TargetProcessName))
        {
            ValidationError = LocalizationManager.Get("Ed_ErrTabOrProcRequired");
            return null;
        }

        if (NewConditionType == ConditionType.VariableMatches && string.IsNullOrWhiteSpace(cond.VariableKey))
        {
            ValidationError = LocalizationManager.Get("Sec_VarKeyRequired");
            return null;
        }

        if (NewConditionType == ConditionType.ContextProfileActive && !cond.TargetContextProfileId.HasValue)
        {
            ValidationError = LocalizationManager.Get("Sec_ProfileRequired");
            return null;
        }

        if (NewConditionType == ConditionType.WifiSsidMatches && string.IsNullOrWhiteSpace(cond.TargetWifiSsid))
        {
            ValidationError = LocalizationManager.Get("Sec_WifiSsidRequired");
            return null;
        }

        if (NewConditionType == ConditionType.PluginCondition &&
            (string.IsNullOrWhiteSpace(cond.PluginId) || string.IsNullOrWhiteSpace(cond.PluginComponentId)))
        {
            ValidationError = LocalizationManager.Get("Sec_PluginComponentRequired");
            return null;
        }

        return cond;
    }

    private void AddCondition()
    {
        var cond = TryBuildConditionFromFields();
        if (cond is not null)
        {
            Conditions.Add(cond);
            SyncFlowDesigner();
        }
    }

    private void AddConditionToFlowStep()
    {
        var cond = TryBuildConditionFromFields();
        if (cond is not null)
        {
            StagedFlowConditions.Add(cond);
        }
    }

    private ActionConfig? TryBuildActionFromFields(int order)
    {
        ValidationError = string.Empty;

        if (NewActionType == ActionType.TriggerRule && SelectedTargetRule is null)
        {
            ValidationError = LocalizationManager.Get("Ed_ErrTargetRule");
            return null;
        }

        var action = new ActionConfig
        {
            Order = order,
            StepId = NewActionStepId.Trim(),
            Type = NewActionType,
            ExecutablePathOrProcess = NewActionExecutable.Trim(),
            Arguments = NewActionArguments.Trim(),
            AllowForceKillOnTimeout = NewActionAllowForceKill,
            FolderPath = NewActionFolderPath.Trim(),
            Url = NewActionUrl.Trim(),
            NotificationTitle = NewActionNotificationTitle.Trim(),
            NotificationMessage = NewActionNotificationMessage.Trim(),
            DelaySeconds = Math.Clamp(NewActionDelaySeconds, 1, 3600),
            CommandText = NewActionCommandText.Trim(),
            WorkingDirectory = NewActionWorkingDir.Trim(),
            RequireConfirmation = NewActionRequireConfirmation,
            TargetWindowTitle = NewActionWindowTitle.Trim(),
            TargetTabId = NewActionTabId.Trim(),
            TitleMatchMode = NewActionTitleMatchMode,
            ClipboardText = NewActionClipboardText,
            NoteFileName = string.IsNullOrWhiteSpace(NewActionNoteFileName) ? "bitacora.txt" : NewActionNoteFileName.Trim(),
            NoteContent = NewActionNoteContent,
            TargetRuleId = SelectedTargetRule?.Id,
            TargetRuleName = SelectedTargetRule?.Name ?? string.Empty,
            VariableScope = NewActionType == ActionType.ResetDailyState ? VariableScope.Daily : NewActionVarScope,
            VariableKey = NewActionVarKey.Trim(),
            VariableDataType = NewActionType == ActionType.IncrementCounter ? VariableDataType.Number : NewActionVarDataType,
            VariableOperation = NewActionType == ActionType.IncrementCounter ? VariableOperation.Increment : NewActionVarOperation,
            VariableValue = NewActionVarValue,
            VolumePercent = Math.Clamp(NewActionVolumePercent, 0, 100),
            VolumeMute = NewActionVolumeMute,
            BrightnessPercent = Math.Clamp(NewActionBrightnessPercent, 0, 100),
            PowerPlan = NewActionPowerPlan,
            FocusAssistEnable = NewActionFocusAssistEnable,
            DesktopDirection = NewActionDesktopDirection,
            WindowLayout = NewActionWindowLayout,
            TargetMonitorIndex = Math.Clamp(NewActionMonitorIndex, 1, 16),
            AlwaysOnTopEnable = true,
            SourceFilePath = NewActionSourceFilePath.Trim(),
            DestinationPath = NewActionDestinationPath.Trim(),
            RenamePattern = NewActionRenamePattern.Trim(),
            CleanMaxAgeHours = Math.Clamp(NewActionCleanMaxAgeHours, 1, 8760),
            VpnName = NewActionVpnName.Trim(),
            VpnDisconnect = NewActionVpnDisconnect,
            BlockedDomains = NewActionBlockedDomains.Trim(),
            BlockDurationMinutes = Math.Clamp(NewActionBlockDurationMinutes, 1, 1440),
            NetworkBlockAction = NewActionNetworkBlockAction,
            WebhookUrl = NewActionWebhookUrl.Trim(),
            WebhookPayloadTemplate = NewActionWebhookPayload,
            EmailRecipient = NewActionEmailRecipient.Trim(),
            EmailSubject = NewActionEmailSubject,
            EmailBodyTemplate = NewActionEmailBody,
            CalendarEventTitle = NewActionCalendarTitle.Trim(),
            CalendarDurationMinutes = Math.Clamp(NewActionCalendarDurationMinutes, 5, 1440),
            TargetContextProfileId = SelectedActionContextProfile?.Id,
            TargetContextProfileName = SelectedActionContextProfile?.Name ?? string.Empty,
            PluginId = SelectedActionPlugin?.Manifest.PluginId ?? string.Empty,
            PluginComponentId = SelectedActionPluginComponent?.ComponentId ?? string.Empty,
            PluginParameters = ParseKeyValuePairs(NewActionPluginParamsText)
        };

        var check = _securityGuard.ValidateActionDefinition(action, allowCustomCommands: true, ownerRuleId: _sourceRule.Id);
        if (!check.IsValid)
        {
            ValidationError = check.ErrorMessage ?? LocalizationManager.Get("Ed_ErrInvalidAction");
            return null;
        }

        return action;
    }

    private void ClearActionInputs()
    {
        NewActionStepId = string.Empty;
        NewActionExecutable = string.Empty;
        NewActionArguments = string.Empty;
        NewActionFolderPath = string.Empty;
        NewActionUrl = string.Empty;
        NewActionNotificationTitle = string.Empty;
        NewActionNotificationMessage = string.Empty;
        NewActionCommandText = string.Empty;
        NewActionWindowTitle = string.Empty;
        NewActionTabId = string.Empty;
        NewActionClipboardText = string.Empty;
        NewActionNoteContent = string.Empty;
        NewActionVarKey = string.Empty;
        NewActionVarValue = string.Empty;
        NewActionSourceFilePath = string.Empty;
        NewActionDestinationPath = string.Empty;
        NewActionRenamePattern = string.Empty;
        NewActionVpnName = string.Empty;
        NewActionBlockedDomains = string.Empty;
        NewActionWebhookUrl = string.Empty;
        NewActionEmailRecipient = string.Empty;
        NewActionCalendarTitle = string.Empty;
    }

    private void AddActionTo(ObservableCollection<ActionConfig> targetList)
    {
        var action = TryBuildActionFromFields(targetList.Count);
        if (action is null) return;
        targetList.Add(action);
        ClearActionInputs();
    }

    private ActionConfig? TryBuildFallbackAction()
    {
        if (!NewFlowEnableFallback) return null;

        var fb = new ActionConfig
        {
            Type = NewFlowFallbackType,
            ExecutablePathOrProcess = NewFlowFallbackTarget.Trim(),
            FolderPath = NewFlowFallbackTarget.Trim(),
            Url = NewFlowFallbackTarget.Trim(),
            NotificationTitle = string.IsNullOrWhiteSpace(NewFlowFallbackTarget) ? "Fallback" : NewFlowFallbackTarget.Trim(),
            NotificationMessage = string.IsNullOrWhiteSpace(NewFlowFallbackMessage) ? "{step_error}" : NewFlowFallbackMessage.Trim(),
            ClipboardText = NewFlowFallbackMessage.Trim(),
            NoteContent = NewFlowFallbackMessage.Trim(),
            CommandText = NewFlowFallbackTarget.Trim(),
            RequireConfirmation = true,
            VariableKey = NewFlowFallbackTarget.Trim(),
            VariableValue = NewFlowFallbackMessage.Trim(),
            DelaySeconds = 3
        };

        var check = _securityGuard.ValidateActionDefinition(fb, allowCustomCommands: true, ownerRuleId: _sourceRule.Id);
        if (!check.IsValid)
        {
            ValidationError = check.ErrorMessage ?? LocalizationManager.Get("Ed_ErrInvalidAction");
            return null;
        }
        return fb;
    }

    private void AddFlowStep()
    {
        ValidationError = string.Empty;
        var step = new FlowStep
        {
            StepType = NewFlowStepType,
            Label = NewFlowLabel.Trim(),
            RetryCount = Math.Clamp(NewFlowRetryCount, 0, 5),
            RetryDelaySeconds = Math.Clamp(NewFlowRetryDelaySeconds, 1, 120),
            UseExponentialBackoff = NewFlowUseExponentialBackoff,
            ConditionMatchMode = NewFlowConditionMatchMode,
            MaxIterations = Math.Clamp(NewFlowMaxIterations, 1, 50),
            LoopIntervalSeconds = Math.Clamp(NewFlowLoopIntervalSeconds, 1, 300),
            WaitTimeoutSeconds = Math.Clamp(NewFlowWaitTimeoutSeconds, 1, 3600)
        };

        if (NewFlowStepType == FlowStepType.Action)
        {
            var action = TryBuildActionFromFields(0);
            if (action is null) return;
            step.Action = action;
            step.FallbackAction = TryBuildFallbackAction();
            if (NewFlowEnableFallback && step.FallbackAction is null) return;
        }
        else if (NewFlowStepType is FlowStepType.IfElse or FlowStepType.LoopUntil or FlowStepType.WaitForCondition)
        {
            if (StagedFlowConditions.Count > 0)
            {
                step.Conditions = StagedFlowConditions.Select(c => c.Clone()).ToList();
            }
            else if (Conditions.Count > 0 && NewFlowStepType != FlowStepType.WaitForCondition)
            {
                step.Conditions = Conditions.Select(c => c.Clone()).ToList();
            }
        }

        List<FlowStep> destination = RootFlowSteps;
        if (SelectedFlowInsertTarget != FlowInsertTarget.Root)
        {
            if (SelectedFlowDisplayItem is null)
            {
                ValidationError = LocalizationManager.Get("Ed_FlowSelectParentErr");
                return;
            }

            var parent = SelectedFlowDisplayItem.Step;
            if (SelectedFlowInsertTarget == FlowInsertTarget.SelectedThenOrLoopBody)
            {
                if (parent.StepType is not (FlowStepType.IfElse or FlowStepType.LoopUntil))
                {
                    ValidationError = LocalizationManager.Get("Ed_FlowSelectIfOrLoopErr");
                    return;
                }
                destination = parent.ThenSteps;
            }
            else if (SelectedFlowInsertTarget == FlowInsertTarget.SelectedElse)
            {
                if (parent.StepType != FlowStepType.IfElse)
                {
                    ValidationError = LocalizationManager.Get("Ed_FlowSelectIfErr");
                    return;
                }
                destination = parent.ElseSteps;
            }
            else if (SelectedFlowInsertTarget == FlowInsertTarget.SelectedParallelNewBranch)
            {
                if (parent.StepType != FlowStepType.Parallel)
                {
                    ValidationError = LocalizationManager.Get("Ed_FlowSelectParallelErr");
                    return;
                }
                var branch = new List<FlowStep>();
                parent.ParallelBranches.Add(branch);
                destination = branch;
            }
        }

        destination.Add(step);
        if (NewFlowStepType == FlowStepType.Action)
        {
            ClearActionInputs();
        }
        StagedFlowConditions.Clear();
        NewFlowLabel = string.Empty;
        RebuildFlowTreePreview();
        SyncFlowDesigner();
    }

    private void RemoveFlowStep(FlowTreeDisplayItem? item)
    {
        if (item is null) return;
        item.OwnerList.Remove(item.Step);
        RebuildFlowTreePreview();
        SyncFlowDesigner();
    }

    private void ConvertActionsToFlow()
    {
        if (Actions.Count == 0) return;
        foreach (var act in Actions.OrderBy(a => a.Order))
        {
            RootFlowSteps.Add(new FlowStep
            {
                StepType = FlowStepType.Action,
                Label = act.Summary,
                Action = act.Clone()
            });
        }
        RebuildFlowTreePreview();
        SyncFlowDesigner();
    }

    private void RebuildFlowTreePreview()
    {
        FlowTreeItems.Clear();
        AppendFlowItems(RootFlowSteps, "Main", 0);
        OnPropertyChanged(nameof(HasFlowSteps));
    }

    private void SyncFlowDesigner()
    {
        if (FlowDesigner is null) return;
        var trig = BuildTriggerSnapshot();
        FlowDesigner.SyncFromRuleState(
            trig,
            Conditions.ToList(),
            ConditionMatchMode,
            RootFlowSteps,
            Actions.ToList(),
            FinallyActions.ToList());
        RefreshLivePreview();
    }

    public void RefreshLivePreview()
    {
        var candidate = BuildRule();
        var report = RuleNarrativeBuilder.BuildNarrative(candidate);
        var validation = RuleNarrativeBuilder.BuildLiveValidation(
            candidate,
            _existingRules,
            _securityGuard,
            _diagnosticsService as RuleDiagnosticsService);

        LiveNarrative = report;
        LiveValidation = validation;

        LiveStepSentences.Clear();
        foreach (var stepLine in report.StepSentences)
        {
            LiveStepSentences.Add(stepLine);
        }

        LiveValidationIssues.Clear();
        foreach (var issue in validation.Issues)
        {
            LiveValidationIssues.Add(issue);
        }

        OnPropertyChanged(nameof(LiveSecurityRiskDisplay));
        OnPropertyChanged(nameof(HasFinallySentence));
    }

    private async Task GenerateFromNlpAsync()
    {
        if (string.IsNullOrWhiteSpace(NlpPrompt))
        {
            ValidationError = LocalizationManager.Get("Nlp_PromptRequired");
            return;
        }

        IsNlpGenerating = true;
        try
        {
            var result = _nlpParser is not null
                ? await _nlpParser.ParseAsync(NlpPrompt, _existingProfiles)
                : new NaturalLanguageRuleParser(
                    new SettingsService(new NullStartupService(), new AppLogger(System.IO.Path.GetTempPath())),
                    _securityGuard,
                    new AppLogger(System.IO.Path.GetTempPath())).ParseOffline(NlpPrompt, _existingProfiles);

            var draft = result.DraftRule;
            draft.IsEnabled = false;
            LoadFromRule(draft);

            var notes = string.Join(" · ", result.InterpretationSteps);
            NlpFeedbackText = result.Warnings.Count > 0
                ? $"{LocalizationManager.Format("Nlp_GeneratedConfidenceFormat", result.ConfidencePercent)} ({notes}) | {string.Join("; ", result.Warnings)}"
                : $"{LocalizationManager.Format("Nlp_GeneratedConfidenceFormat", result.ConfidencePercent)} ({notes})";
        }
        catch (Exception ex)
        {
            NlpFeedbackText = ex.Message;
        }
        finally
        {
            IsNlpGenerating = false;
        }
    }

    private void OpenSimulatorDialog()
    {
        var candidate = BuildRule();
        var simVm = new RuleSimulatorViewModel(_simulatorService, _diagnosticsService, _existingRules, candidate);
        var win = new Views.RuleSimulatorWindow(simVm)
        {
            Owner = System.Windows.Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
        };
        win.ShowDialog();
    }

    private static Dictionary<string, string> ParseKeyValuePairs(string raw)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw)) return dict;
        var tokens = raw.Split(new[] { '\r', '\n', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            int idx = token.IndexOf('=');
            if (idx <= 0) continue;
            var k = token[..idx].Trim();
            var v = token[(idx + 1)..].Trim();
            if (!string.IsNullOrWhiteSpace(k))
            {
                dict[k] = v;
            }
        }
        return dict;
    }

    private static string FormatKeyValuePairs(IReadOnlyDictionary<string, string> dict)
        => dict.Count == 0 ? string.Empty : string.Join("; ", dict.Select(kv => $"{kv.Key}={kv.Value}"));

    private sealed class NullStartupService : IStartupService
    {
        public bool IsStartupEnabled() => false;
        public void SetStartupEnabled(bool enabled) { }
    }

    private void AppendFlowItems(List<FlowStep> steps, string badge, int depth)
    {
        foreach (var step in steps)
        {
            FlowTreeItems.Add(new FlowTreeDisplayItem
            {
                Step = step,
                OwnerList = steps,
                BranchBadge = badge,
                IndentMargin = new Thickness(depth * 18, 0, 0, 5)
            });

            if (step.ThenSteps.Count > 0)
            {
                AppendFlowItems(step.ThenSteps, step.StepType == FlowStepType.LoopUntil ? "LoopBody" : "Then", depth + 1);
            }
            if (step.ElseSteps.Count > 0)
            {
                AppendFlowItems(step.ElseSteps, "Else", depth + 1);
            }
            for (int i = 0; i < step.ParallelBranches.Count; i++)
            {
                AppendFlowItems(step.ParallelBranches[i], $"Parallel #{i + 1}", depth + 1);
            }
        }
    }

    private void MoveAction(ActionConfig? action, int delta)
    {
        if (action is null) return;
        int index = Actions.IndexOf(action);
        int target = index + delta;
        if (index < 0 || target < 0 || target >= Actions.Count) return;

        Actions.Move(index, target);
        for (int i = 0; i < Actions.Count; i++)
        {
            Actions[i].Order = i;
        }
    }

    private void Save()
    {
        ValidationError = string.Empty;

        if (SelectedTriggerType == TriggerType.Schedule &&
            !TimeSpan.TryParseExact(ScheduleTimeText, @"hh\:mm", CultureInfo.InvariantCulture, out _))
        {
            ValidationError = LocalizationManager.Get("Ed_ErrScheduleFormat");
            return;
        }

        var candidate = BuildRule();
        var result = _securityGuard.ValidateRule(candidate);
        if (!result.IsValid)
        {
            ValidationError = result.ErrorMessage ?? LocalizationManager.Get("Ed_ErrRuleErrors");
            return;
        }

        var cycleCheck = _securityGuard.ValidateRuleGraphCycles(candidate, _existingRules);
        if (!cycleCheck.IsValid)
        {
            ValidationError = cycleCheck.ErrorMessage ?? LocalizationManager.Get("Ed_ErrRuleErrors");
            return;
        }

        CloseRequested?.Invoke(this, true);
    }

    public TriggerConfig BuildTriggerSnapshot()
    {
        TimeSpan.TryParseExact(ScheduleTimeText, @"hh\:mm", CultureInfo.InvariantCulture, out var parsedTime);

        return new TriggerConfig
        {
            Type = SelectedTriggerType,
            ScheduleTime = parsedTime,
            Recurrence = SelectedRecurrence,
            OneTimeDateLocal = OneTimeDate,
            DaysOfWeek = CollectSelectedDays(),
            TargetProcessName = TriggerTargetProcess.Trim(),
            TargetWindowTitle = TriggerTargetWindowTitle.Trim(),
            TargetTabId = TriggerTargetTabId.Trim(),
            TitleMatchMode = TriggerTitleMatchMode,
            ThresholdMinutes = Math.Clamp(TriggerThresholdMinutes, 1, 1440),
            IntervalMinutes = Math.Clamp(TriggerIntervalMinutes, 1, 1440),
            MinimumIdleMinutesForResume = Math.Clamp(TriggerResumeIdleMinutes, 1, 1440),
            WifiMode = TriggerWifiMode,
            TargetWifiSsid = TriggerTargetWifiSsid.Trim(),
            BatteryPercentThreshold = Math.Clamp(TriggerBatteryPercentThreshold, 5, 95),
            RequirePluggedIn = TriggerRequirePluggedIn,
            RequireExternalMonitorConnected = TriggerRequireExternalMonitor,
            AudioMode = TriggerAudioMode,
            SessionLocked = TriggerSessionLocked,
            WatchedFolderPath = TriggerWatchedFolderPath.Trim(),
            WatchedFileExtension = string.IsNullOrWhiteSpace(TriggerWatchedFileExtension) ? "*" : TriggerWatchedFileExtension.Trim(),
            MediaKind = TriggerMediaKind,
            MediaExpectActive = TriggerMediaExpectActive,
            TargetContextProfileId = SelectedTriggerContextProfile?.Id,
            TargetContextProfileName = SelectedTriggerContextProfile?.Name ?? string.Empty,
            PluginId = SelectedTriggerPlugin?.Manifest.PluginId ?? string.Empty,
            PluginComponentId = SelectedTriggerPluginComponent?.ComponentId ?? string.Empty,
            PluginParameters = ParseKeyValuePairs(TriggerPluginParamsText)
        };
    }

    public AutomationRule BuildRule()
    {
        var trigger = BuildTriggerSnapshot();

        var orderedActions = Actions.Select((a, idx) =>
        {
            var clone = a.Clone();
            clone.Order = idx;
            return clone;
        }).ToList();

        var orderedFinally = FinallyActions.Select((a, idx) =>
        {
            var clone = a.Clone();
            clone.Order = idx;
            return clone;
        }).ToList();

        return new AutomationRule
        {
            Id = _sourceRule.Id,
            Name = Name.Trim(),
            Description = Description.Trim(),
            IsEnabled = IsEnabled,
            CooldownSeconds = Math.Clamp(CooldownSeconds, 0, 86400),
            StopOnActionError = StopOnActionError,
            Priority = Math.Clamp(Priority, 0, 100),
            IgnoreQuietHours = IgnoreQuietHours,
            BypassGlobalRateLimit = BypassGlobalRateLimit,
            ConditionMatchMode = ConditionMatchMode,
            Trigger = trigger,
            Conditions = Conditions.Select(c => c.Clone()).ToList(),
            Actions = orderedActions,
            FlowSteps = RootFlowSteps.Select(s => s.Clone()).ToList(),
            FinallyActions = orderedFinally,
            LastExecutedUtc = _sourceRule.LastExecutedUtc,
            NextScheduledExecutionUtc = trigger.Type == TriggerType.Schedule && IsEnabled
                ? ScheduleHelper.CalculateNextExecutionUtc(trigger, DateTime.Now)
                : null,
            CreatedUtc = _sourceRule.CreatedUtc,
            UpdatedUtc = DateTime.UtcNow
        };
    }

    private List<DayOfWeek> CollectSelectedDays()
    {
        var list = new List<DayOfWeek>();
        if (TrigMon) list.Add(DayOfWeek.Monday);
        if (TrigTue) list.Add(DayOfWeek.Tuesday);
        if (TrigWed) list.Add(DayOfWeek.Wednesday);
        if (TrigThu) list.Add(DayOfWeek.Thursday);
        if (TrigFri) list.Add(DayOfWeek.Friday);
        if (TrigSat) list.Add(DayOfWeek.Saturday);
        if (TrigSun) list.Add(DayOfWeek.Sunday);
        return list;
    }

    private List<DayOfWeek> CollectConditionDays()
    {
        var list = new List<DayOfWeek>();
        if (CondMon) list.Add(DayOfWeek.Monday);
        if (CondTue) list.Add(DayOfWeek.Tuesday);
        if (CondWed) list.Add(DayOfWeek.Wednesday);
        if (CondThu) list.Add(DayOfWeek.Thursday);
        if (CondFri) list.Add(DayOfWeek.Friday);
        if (CondSat) list.Add(DayOfWeek.Saturday);
        if (CondSun) list.Add(DayOfWeek.Sunday);
        return list;
    }
}
