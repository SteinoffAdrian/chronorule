namespace ChronoRule.Core.Models;

public enum AppLanguage
{
    SpanishArgentina = 0,
    SpanishNeutral = 1,
    English = 2,
    Portuguese = 3
}

public enum ThemeMode
{
    Light = 0,
    Dark = 1
}

public enum StyleProfile
{
    ModernVibrant = 0,
    Minimalist = 1,
    EditorialSober = 2,
    CyberNeon = 3,
    NordicSlate = 4,
    WarmAmber = 5
}

public enum AccentPreset
{
    ProfileDefault = 0,
    Indigo = 1,
    Cyan = 2,
    Emerald = 3,
    Rose = 4,
    Amber = 5,
    Violet = 6,
    Monochrome = 7,
    Custom = 8
}

public enum UiDensity
{
    Compact = 0,
    Normal = 1,
    Spacious = 2
}

public enum CornerStyle
{
    Sharp = 0,
    Balanced = 1,
    Rounded = 2
}

public enum BorderContrastMode
{
    Subtle = 0,
    Defined = 1,
    HighContrast = 2
}

public enum FontScaleMode
{
    Small = 0,
    Normal = 1,
    Large = 2,
    ExtraLarge = 3
}

public enum SessionState
{
    Active = 0,
    Completed = 1,
    InterruptedRecovered = 2,
    Idle = 3
}

public enum TitleMatchMode
{
    Contains = 0,
    Exact = 1,
    StartsWith = 2,
    EndsWith = 3,
    Regex = 4,
    TabId = 5
}

public enum ConditionMatchMode
{
    All = 0,
    Any = 1
}

public enum TriggerType
{
    Schedule = 0,
    ApplicationStarted = 1,
    ApplicationClosed = 2,
    ApplicationFocused = 3,
    IdleTimeReached = 4,
    ActivityResumed = 5,
    SystemStartup = 6,
    ContinuousActivityReached = 7,
    WindowTitleChanged = 8,
    TabFocused = 9,
    PeriodicInterval = 10,
    DailyActiveReached = 11,
    WindowTitleClosed = 12,
    // v4 Part 3: System, hardware, network, file, clipboard & context triggers
    WifiChanged = 13,
    BatteryLowOrPowerChanged = 14,
    ExternalMonitorChanged = 15,
    AudioDeviceChanged = 16,
    SessionLockChanged = 17,
    UsbDriveInserted = 18,
    WatchedFolderFileCreated = 19,
    ClipboardChanged = 20,
    CameraOrMicActiveChanged = 21,
    ContextProfileChanged = 22,
    // v4 Part 4: Plugins
    PluginEvent = 23,
    ManualOnly = 24
}

public enum ScheduleRecurrence
{
    Once = 0,
    Daily = 1,
    Weekly = 2,
    Weekdays = 3,
    Weekends = 4
}

public enum ConditionType
{
    TimeRange = 0,
    DaysOfWeek = 1,
    ApplicationRunning = 2,
    ApplicationFocused = 3,
    IdleState = 4,
    RuleEnabled = 5,
    ContinuousActivityMinutes = 6,
    WindowTitleMatches = 7,
    TabUniqueIdActive = 8,
    AnyProcessRunning = 9,
    DailyActiveMinutes = 10,
    TabOpenAnywhere = 11,
    VariableMatches = 12,
    LastStepSucceeded = 13,
    // v4 Part 3: Context & environment conditions
    ContextProfileActive = 14,
    WifiSsidMatches = 15,
    BatteryOrPowerState = 16,
    CameraOrMicActive = 17,
    // v4 Part 4: Plugins
    PluginCondition = 18
}

public enum ActionType
{
    OpenApplication = 0,
    CloseApplication = 1,
    OpenFolder = 2,
    OpenUrl = 3,
    ShowNotification = 4,
    WaitDelay = 5,
    CustomCommand = 6,
    FocusWindow = 7,
    MinimizeWindow = 8,
    MaximizeWindow = 9,
    CloseWindowByTitle = 10,
    CopyToClipboard = 11,
    WriteNoteToFile = 12,
    PlaySystemSound = 13,
    TriggerRule = 14,
    SetVariable = 15,
    IncrementCounter = 16,
    ResetDailyState = 17,
    // v4 Part 3: System (7)
    SetSystemVolume = 18,
    SetScreenBrightness = 19,
    LockWorkstation = 20,
    SuspendSystem = 21,
    SetPowerPlan = 22,
    SetFocusAssistMode = 23,
    SwitchVirtualDesktop = 24,
    // Windows layout (4)
    ArrangeWindowsGrid = 25,
    MoveWindowToMonitor = 26,
    ToggleWindowAlwaysOnTop = 27,
    ResizeWindowByProfile = 28,
    // Files (6)
    MoveFile = 29,
    CopyFile = 30,
    RenameFile = 31,
    OrganizeFolderByRules = 32,
    CreateDailyFolder = 33,
    CleanTempFiles = 34,
    // Network (2)
    ManageVpnConnection = 35,
    BlockSiteTemporarily = 36,
    // Communication (3)
    SendWebhook = 37,
    SendEmailSummary = 38,
    WriteCalendarEvent = 39,
    // Text & Captures (3)
    CaptureWindowScreenshot = 40,
    WriteDailyJournalTemplate = 41,
    CopyDailyStatsToClipboard = 42,
    // Context Profile (1)
    SwitchContextProfile = 43,
    // v4 Part 4: Plugins
    PluginAction = 44
}

public enum ExecutionStatus
{
    Success = 0,
    Warning = 1,
    Failed = 2,
    Blocked = 3,
    Skipped = 4
}

public enum ConfirmationRiskLevel
{
    Normal = 0,
    Elevated = 1,
    Destructive = 2
}

public enum VariableScope
{
    Global = 0,
    Rule = 1,
    Daily = 2
}

public enum VariableDataType
{
    Text = 0,
    Number = 1,
    Boolean = 2,
    DateTime = 3
}

public enum VariableOperation
{
    Set = 0,
    Increment = 1,
    Decrement = 2,
    Append = 3,
    Toggle = 4,
    Clear = 5
}

public enum VariableCompareOperator
{
    Equals = 0,
    NotEquals = 1,
    GreaterThan = 2,
    LessThan = 3,
    Contains = 4,
    IsTrue = 5,
    IsFalse = 6,
    IsEmpty = 7,
    IsNotEmpty = 8
}

public enum FlowStepType
{
    Action = 0,
    IfElse = 1,
    LoopUntil = 2,
    WaitForCondition = 3,
    Parallel = 4
}

public enum UndoCommandType
{
    ReopenProcess = 0,
    RestoreWindowState = 1,
    RestoreClipboard = 2,
    RestoreVariable = 3,
    // v4 Part 3 reversible operations
    MoveFileBack = 4,
    RestoreWindowBounds = 5,
    ToggleAlwaysOnTopBack = 6,
    RestoreFocusAssist = 7,
    UnblockSites = 8,
    DisconnectVpn = 9,
    SwitchProfileBack = 10
}

public enum WifiTriggerMode
{
    AnyChange = 0,
    Connected = 1,
    Disconnected = 2,
    SpecificSsid = 3
}

public enum AudioTriggerMode
{
    AnyChange = 0,
    Connected = 1,
    Disconnected = 2
}

public enum MediaDeviceKind
{
    Any = 0,
    Camera = 1,
    Microphone = 2
}

public enum PowerPlanMode
{
    Balanced = 0,
    HighPerformance = 1,
    PowerSaver = 2
}

public enum WindowLayoutPreset
{
    LeftHalf = 0,
    RightHalf = 1,
    TopHalf = 2,
    BottomHalf = 3,
    CenterFocus = 4,
    CompactCorner = 5
}

public enum VirtualDesktopDirection
{
    Next = 0,
    Previous = 1
}

public enum NetworkBlockAction
{
    Block = 0,
    Allow = 1
}

// v4 Part 4: Diagnostics, Template Gallery, Packages, Plugins & External AI
public enum RuleDiagnosticSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2,
    Critical = 3
}

public enum RuleDiagnosticKind
{
    Conflict = 0,
    CycleRisk = 1,
    ImpossibleCondition = 2,
    DuplicateTrigger = 3,
    MissingTarget = 4,
    SecurityWarning = 5,
    LoopBoundsRisk = 6
}

public enum RuleTemplateCategory
{
    Student = 0,
    Developer = 1,
    RemoteWork = 2,
    EyeHealth = 3,
    FileOrganization = 4,
    EndOfDay = 5,
    PowerAndNetwork = 6
}

public enum PluginPermission
{
    ReadActivity = 0,
    ManageWindows = 1,
    NetworkHttp = 2,
    RunExternalProcess = 3,
    ModifyFiles = 4,
    ReadVariables = 5
}

public enum PluginApprovalStatus
{
    PendingApproval = 0,
    Approved = 1,
    Rejected = 2,
    RevokedByChange = 3
}

public enum AiAssistantProvider
{
    OpenAiCompatible = 0,
    Gemini = 1
}

