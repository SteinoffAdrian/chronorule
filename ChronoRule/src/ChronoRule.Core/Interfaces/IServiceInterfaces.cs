using ChronoRule.Core.Models;

namespace ChronoRule.Core.Interfaces;

public interface ISettingsService
{
    AppSettings Current { get; }
    event EventHandler<AppSettings>? SettingsChanged;
    Task LoadAsync(CancellationToken ct = default);
    Task SaveAsync(AppSettings settings, CancellationToken ct = default);
    Task<AppSettings> ResetToDefaultsAsync(CancellationToken ct = default);
    string SettingsFilePath { get; }
}

public sealed class ActivityStateChangedEventArgs : EventArgs
{
    public ForegroundWindowInfo? CurrentWindow { get; init; }
    public bool IsIdle { get; init; }
    public bool IsGuestMode { get; init; }
    public TimeSpan CurrentIdleDuration { get; init; }
    public TimeSpan ContinuousActivityDuration { get; init; }
    public ActivitySession? CurrentSession { get; init; }
}

public sealed class ProcessLifecycleEventArgs : EventArgs
{
    public string ProcessName { get; init; } = string.Empty;
    public bool IsStarted { get; init; }
}

public sealed class IdleTransitionEventArgs : EventArgs
{
    public bool IsNowIdle { get; init; }
    public TimeSpan PreviousIdleDuration { get; init; }
}

public interface IActivityMonitorService : IDisposable
{
    bool IsRunning { get; }
    bool IsUserIdle { get; }
    bool IsGuestMode { get; }
    bool IsEventHookActive { get; }
    bool IsOnBattery { get; }
    double LastTickLatencyMs { get; }
    double AverageTickLatencyMs { get; }
    ForegroundWindowInfo? CurrentForegroundWindow { get; }
    ActivitySession? CurrentActiveSession { get; }
    TimeSpan CurrentContinuousActivity { get; }

    event EventHandler<bool>? MonitoringStateChanged;
    event EventHandler<bool>? GuestModeChanged;
    event EventHandler<ActivityStateChangedEventArgs>? ActivityUpdated;
    event EventHandler<ForegroundWindowInfo>? ForegroundApplicationChanged;
    event EventHandler<ForegroundWindowInfo>? WindowTitleChanged;
    event EventHandler<ProcessLifecycleEventArgs>? ProcessLifecycleChanged;
    event EventHandler<IdleTransitionEventArgs>? IdleStateChanged;
    event EventHandler<TimeSpan>? ContinuousActivityTick;

    Task StartAsync(CancellationToken ct = default);
    Task StopAsync();
    Task SetGuestModeAsync(bool enabled, CancellationToken ct = default);
}

public sealed record UndoExecutionResult(bool Success, string Message, UndoableActionRecord? Record = null);

public interface IVariableService
{
    event EventHandler? VariablesChanged;
    Task InitializeAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AutomationVariable>> GetAllAsync(CancellationToken ct = default);
    Task<AutomationVariable?> GetAsync(VariableScope scope, string key, Guid? ruleId = null, CancellationToken ct = default);
    Task<string?> TryGetValueAsync(VariableScope scope, string key, Guid? ruleId = null, CancellationToken ct = default);
    Task<AutomationVariable> SetAsync(
        VariableScope scope,
        string key,
        VariableDataType dataType,
        string value,
        Guid? ruleId = null,
        CancellationToken ct = default);
    Task<AutomationVariable> MutateAsync(
        VariableScope scope,
        string key,
        VariableDataType dataType,
        VariableOperation operation,
        string operand,
        Guid? ruleId = null,
        CancellationToken ct = default);
    Task DeleteAsync(string compositeKey, CancellationToken ct = default);
    Task ResetDailyStateAsync(CancellationToken ct = default);
    Task EnsureDailyRolloverAsync(CancellationToken ct = default);
    IReadOnlyDictionary<string, string> GetSnapshot(Guid? ruleId = null);
}

public interface IUndoService
{
    event EventHandler? UndoHistoryChanged;
    IReadOnlyList<UndoableActionRecord> GetAvailableUndoActions();
    bool HasAvailableUndoActions { get; }
    void RegisterUndoAction(UndoableActionRecord record);
    void RegisterUndoActions(IEnumerable<UndoableActionRecord> records);
    Task<UndoExecutionResult> UndoByIdAsync(Guid undoId, CancellationToken ct = default);
    Task<UndoExecutionResult> UndoLatestAsync(CancellationToken ct = default);
    Task<List<UndoExecutionResult>> UndoForExecutionLogAsync(long executionLogId, CancellationToken ct = default);
    void PurgeExpired();
}

public interface IAutomationEngine : IDisposable
{
    bool IsRunning { get; }
    bool IsPanicPaused { get; }
    event EventHandler<bool>? EngineStateChanged;
    event EventHandler<bool>? PanicStateChanged;
    event EventHandler<RuleExecutionLog>? RuleExecuted;

    Task StartAsync(CancellationToken ct = default);
    Task StopAsync();
    Task ReloadRulesAsync(CancellationToken ct = default);
    Task<RuleExecutionLog> ExecuteRuleManuallyAsync(Guid ruleId, CancellationToken ct = default);
    Task<int> TriggerPluginEventAsync(string pluginId, string componentId, Dictionary<string, string>? eventData = null, CancellationToken ct = default);
    Task TriggerPanicPauseAsync();
    Task ResumeFromPanicAsync();
}

public interface IDataPortabilityService
{
    Task ExportConfigurationAsync(string filePath, bool includeSettings = true, CancellationToken ct = default);
    Task<(int ImportedCategories, int ImportedMappings, int ImportedRules)> ImportConfigurationAsync(
        string filePath,
        bool overwriteExistingRules = false,
        CancellationToken ct = default);
    Task ExportActivityCsvAsync(string filePath, DateTime startLocal, DateTime endLocal, CancellationToken ct = default);
}

public interface IAppHealthService
{
    Task<AppHealthSnapshot> CaptureSnapshotAsync(CancellationToken ct = default);
    Task<MaintenanceResult> CompactDatabaseAsync(CancellationToken ct = default);
    Task<MaintenanceResult> ArchiveOldHistoryAsync(CancellationToken ct = default);
    Task<int> CleanOldLogsAsync(int retentionDays = 14);
}

public interface IBackupService
{
    string BackupsDirectory { get; }
    Task<string> CreateBackupAsync(string? destinationPath = null, string? passphrase = null, bool includeHistory = true, CancellationToken ct = default);
    Task<BackupPreview> PreviewBackupAsync(string filePath, string? passphrase = null, CancellationToken ct = default);
    Task<BackupRestoreResult> RestoreBackupAsync(string filePath, string? passphrase = null, bool restoreHistory = true, bool overwriteRules = false, CancellationToken ct = default);
    Task<SyncResult> SyncWithFolderAsync(string syncFolderPath, CancellationToken ct = default);
    Task<bool> RunScheduledBackupIfDueAsync(CancellationToken ct = default);
}

public sealed class ContextProfileChangedEventArgs : EventArgs
{
    public ContextProfile? PreviousProfile { get; init; }
    public ContextProfile? CurrentProfile { get; init; }
    public bool IsAutomaticSwitch { get; init; }
    public string Reason { get; init; } = string.Empty;
}

public interface IContextProfileService
{
    ContextProfile? ActiveProfile { get; }
    event EventHandler<ContextProfileChangedEventArgs>? ActiveProfileChanged;

    Task InitializeAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ContextProfile>> GetAllAsync(CancellationToken ct = default);
    Task<ContextProfile?> SetActiveProfileAsync(Guid? profileId, bool isAutomatic = false, string reason = "", CancellationToken ct = default);
    Task<ContextProfile> SaveProfileAsync(ContextProfile profile, CancellationToken ct = default);
    Task DeleteProfileAsync(Guid profileId, CancellationToken ct = default);
    Task EvaluateAutoSwitchAsync(
        string? wifiSsid,
        IReadOnlyCollection<string> runningProcesses,
        bool isOnBattery,
        int externalMonitorCount,
        bool isMediaActive,
        DateTime nowLocal,
        CancellationToken ct = default);
}

public interface IRuleSimulatorService
{
    Task<SimulationResult> SimulateRuleAsync(AutomationRule rule, int lookbackDays = 14, CancellationToken ct = default);
}

public interface IRuleDiagnosticsService
{
    IReadOnlyList<RuleDiagnosticIssue> AnalyzeSingleRule(AutomationRule candidate, IReadOnlyList<AutomationRule> existingRules);
    IReadOnlyList<RuleDiagnosticIssue> AnalyzeRuleSet(IReadOnlyList<AutomationRule> rules);
}

public interface INaturalLanguageRuleParser
{
    NaturalLanguageParseResult ParseOffline(string prompt, IReadOnlyList<ContextProfile>? profiles = null);
    Task<NaturalLanguageParseResult> ParseAsync(string prompt, IReadOnlyList<ContextProfile>? profiles = null, CancellationToken ct = default);
}

public interface IRulePackageService
{
    Task<ShareableRulePackage> CreateRulePackageAsync(AutomationRule rule, ContextProfile? linkedProfile = null);
    Task<ShareableRulePackage> CreateProfilePackageAsync(ContextProfile profile, IReadOnlyList<AutomationRule> rules);
    Task ExportPackageAsync(ShareableRulePackage package, string filePath, CancellationToken ct = default);
    Task<(ShareableRulePackage? Package, bool ChecksumValid, PackageSecuritySummary? Security, string? Error)> InspectPackageAsync(string filePath, CancellationToken ct = default);
    Task<PackageImportResult> ImportPackageAsync(string filePath, bool overwriteExisting = false, bool allowUnsafeOverride = false, CancellationToken ct = default);
}

public interface IPluginService
{
    string PluginsDirectory { get; }
    event EventHandler? PluginsChanged;

    Task ReloadPluginsAsync(CancellationToken ct = default);
    IReadOnlyList<PluginStateRecord> GetAllPlugins();
    IReadOnlyList<PluginStateRecord> GetApprovedPlugins();
    Task ApprovePluginAsync(string pluginId, CancellationToken ct = default);
    Task RejectPluginAsync(string pluginId, bool revoke = false, CancellationToken ct = default);
    bool EvaluatePluginCondition(ConditionConfig condition, AutomationRule rule, IReadOnlyDictionary<string, string>? runtimeVariables, string? processName, string? windowTitle);
    Task<PluginExecutionResult> ExecutePluginActionAsync(
        ActionConfig action,
        AutomationRule rule,
        IReadOnlyDictionary<string, string> expandedTokens,
        CancellationToken ct = default);
}

public interface ILocalApiServerService : IDisposable
{
    bool IsListening { get; }
    int ActivePort { get; }
    Task ApplySettingsAsync(AppSettings settings);
    Task StopAsync();
}

public interface IFocusAnalyticsService
{
    Task<FocusQualitySummary> AnalyzeFocusQualityAsync(
        DateTime startLocal,
        DateTime endLocal,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default);

    Task<WeeklyHeatmapData> BuildWeeklyHeatmapAsync(
        DateTime endLocal,
        int lookbackDays = 28,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default);

    Task<PeriodComparisonResult> ComparePeriodsAsync(
        DateTime periodAStartLocal,
        DateTime periodAEndLocal,
        DateTime periodBStartLocal,
        DateTime periodBEndLocal,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default);

    Task<IReadOnlyList<UsageInsight>> GenerateInsightsAsync(
        DateTime endLocal,
        int lookbackDays = 21,
        CancellationToken ct = default);
}

public interface IUsageReportService
{
    Task<UsageReportDocument> BuildReportAsync(
        DateTime startLocal,
        DateTime endLocal,
        string reportKind = "Custom",
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default);

    Task ExportReadableReportAsync(
        string filePath,
        DateTime startLocal,
        DateTime endLocal,
        string reportKind = "Custom",
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default);

    Task ExportEnhancedCsvAsync(
        string filePath,
        DateTime startLocal,
        DateTime endLocal,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default);

    Task<bool> DispatchReportAsync(
        UsageReportDocument report,
        bool showNotification,
        bool sendWebhook,
        bool sendEmail,
        CancellationToken ct = default);

    Task<int> CheckAndDispatchScheduledReportsAsync(DateTime nowLocal, CancellationToken ct = default);
}

