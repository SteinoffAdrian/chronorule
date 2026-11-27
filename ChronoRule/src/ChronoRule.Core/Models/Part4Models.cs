using System.Text.Json.Serialization;
using ChronoRule.Core.Localization;

namespace ChronoRule.Core.Models;

public sealed class SimulationMatchRecord
{
    public DateTime TimestampLocal { get; set; }
    public string TriggerSource { get; set; } = string.Empty;
    public string MatchedAppOrTab { get; set; } = string.Empty;
    public bool WouldExecute { get; set; }
    public string SkipReason { get; set; } = string.Empty;
    public List<string> SimulatedActions { get; set; } = new();
    public List<string> ConditionTrace { get; set; } = new();

    [JsonIgnore]
    public string DisplayTime => TimestampLocal.ToString("dd/MM/yyyy HH:mm:ss");

    [JsonIgnore]
    public string StatusText => WouldExecute
        ? LocalizationManager.Get("Sim_WouldExecute")
        : SkipReason;

    [JsonIgnore]
    public string ActionsPreview => SimulatedActions.Count > 0
        ? string.Join(" → ", SimulatedActions)
        : "—";
}

public sealed class SimulationResult
{
    public Guid RuleId { get; set; }
    public string RuleName { get; set; } = string.Empty;
    public int LookbackDays { get; set; }
    public int SessionsInspected { get; set; }
    public int TotalTriggerMatches { get; set; }
    public int WouldExecuteCount { get; set; }
    public int SkippedByConditionCount { get; set; }
    public int SkippedByCooldownCount { get; set; }
    public bool UsesRealtimeOnlySignals { get; set; }
    public string Notes { get; set; } = string.Empty;
    public List<SimulationMatchRecord> Matches { get; set; } = new();
}

public sealed class RuleDiagnosticIssue
{
    public string IssueId { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public RuleDiagnosticKind Kind { get; set; }
    public RuleDiagnosticSeverity Severity { get; set; }
    public Guid PrimaryRuleId { get; set; }
    public string PrimaryRuleName { get; set; } = string.Empty;
    public Guid? SecondaryRuleId { get; set; }
    public string SecondaryRuleName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Suggestion { get; set; } = string.Empty;

    [JsonIgnore]
    public string SeverityLabel => LocalizationManager.GetEnumLabel(Severity);

    [JsonIgnore]
    public string KindLabel => LocalizationManager.GetEnumLabel(Kind);
}

public sealed class RuleTemplateParameter
{
    public string Key { get; set; } = string.Empty;
    public string LabelKey { get; set; } = string.Empty;
    public string DefaultValue { get; set; } = string.Empty;
    public string CurrentValue { get; set; } = string.Empty;
    public string ValueHint { get; set; } = string.Empty;

    [JsonIgnore]
    public string Label => LocalizationManager.Get(LabelKey);
}

public sealed class RuleTemplateDefinition
{
    public string KindKey { get; set; } = string.Empty;
    public RuleTemplateCategory Category { get; set; }
    public string TitleKey { get; set; } = string.Empty;
    public string DescriptionKey { get; set; } = string.Empty;
    public string PreviewKey { get; set; } = string.Empty;
    public ConfirmationRiskLevel RiskLevel { get; set; } = ConfirmationRiskLevel.Normal;
    public List<RuleTemplateParameter> Parameters { get; set; } = new();

    [JsonIgnore]
    public string Title => LocalizationManager.Get(TitleKey);

    [JsonIgnore]
    public string Description => LocalizationManager.Get(DescriptionKey);

    [JsonIgnore]
    public string PreviewText => LocalizationManager.Get(PreviewKey);

    [JsonIgnore]
    public string CategoryLabel => LocalizationManager.GetEnumLabel(Category);
}

public sealed class PackageSecuritySummary
{
    public ConfirmationRiskLevel MaxRiskLevel { get; set; } = ConfirmationRiskLevel.Normal;
    public int CustomCommandCount { get; set; }
    public int OpenUrlCount { get; set; }
    public int CloseAppOrWindowCount { get; set; }
    public int FileOperationCount { get; set; }
    public int NetworkChangeCount { get; set; }
    public int SystemPowerCount { get; set; }
    public int CommunicationCount { get; set; }
    public int PluginActionCount { get; set; }
    public int TotalRuleCount { get; set; }
    public int TotalActionCount { get; set; }
    public List<string> Findings { get; set; } = new();
    public List<string> ValidationErrors { get; set; } = new();

    [JsonIgnore]
    public bool HasElevatedOrDestructiveRisk =>
        MaxRiskLevel != ConfirmationRiskLevel.Normal || CustomCommandCount > 0 || SystemPowerCount > 0 || FileOperationCount > 0 || NetworkChangeCount > 0;
}

public sealed class ShareableRulePackage
{
    public int PackageFormatVersion { get; set; } = 1;
    public string PackageKind { get; set; } = "Rule"; // "Rule" | "ProfileBundle"
    public string PackageTitle { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
    public string ChecksumSha256 { get; set; } = string.Empty;

    public AutomationRule? Rule { get; set; }
    public ContextProfile? ContextProfile { get; set; }
    public List<AutomationRule> LinkedRules { get; set; } = new();
}

public sealed class PackageImportResult
{
    public bool Imported { get; set; }
    public bool ChecksumValid { get; set; }
    public int RulesImported { get; set; }
    public int ProfilesImported { get; set; }
    public bool CustomCommandsDisabledForSafety { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class PluginComponentSpec
{
    public string ComponentId { get; set; } = string.Empty;
    public string Kind { get; set; } = "Action"; // "Trigger" | "Condition" | "Action"
    public string DisplayName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ExecutionKind { get; set; } = "Notification"; // Notification | OpenUrl | WriteNote | SetVariable | Webhook | Process | MatchProcess | MatchTitle | MatchVariable
    public string TemplateTarget { get; set; } = string.Empty;
    public string TemplateArguments { get; set; } = string.Empty;
    public List<string> ParameterKeys { get; set; } = new();
}

public sealed class PluginManifest
{
    public string PluginId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public string Author { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public List<PluginPermission> RequiredPermissions { get; set; } = new();
    public List<PluginComponentSpec> Triggers { get; set; } = new();
    public List<PluginComponentSpec> Conditions { get; set; } = new();
    public List<PluginComponentSpec> Actions { get; set; } = new();
}

public sealed class PluginStateRecord
{
    public PluginManifest Manifest { get; set; } = new();
    public string FilePath { get; set; } = string.Empty;
    public string ManifestSha256 { get; set; } = string.Empty;
    public PluginApprovalStatus Status { get; set; } = PluginApprovalStatus.PendingApproval;
    public List<PluginPermission> ApprovedPermissions { get; set; } = new();
    public bool IsManifestValid { get; set; }
    public string ValidationMessage { get; set; } = string.Empty;
    public DateTime? ApprovedAtUtc { get; set; }

    [JsonIgnore]
    public string PermissionsSummary => Manifest.RequiredPermissions.Count == 0
        ? LocalizationManager.Get("Common_None")
        : string.Join(", ", Manifest.RequiredPermissions.Select(LocalizationManager.GetEnumLabel));

    [JsonIgnore]
    public string StatusLabel => LocalizationManager.GetEnumLabel(Status);

    [JsonIgnore]
    public bool CanApprove => IsManifestValid && Status != PluginApprovalStatus.Approved;

    [JsonIgnore]
    public bool CanRevoke => Status == PluginApprovalStatus.Approved;
}

public sealed class PluginExecutionResult
{
    public bool Executed { get; set; }
    public ExecutionStatus Status { get; set; } = ExecutionStatus.Success;
    public string Message { get; set; } = string.Empty;
    public Dictionary<string, string> Outputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class NaturalLanguageParseResult
{
    public bool Success { get; set; }
    public int ConfidencePercent { get; set; }
    public bool UsedExternalAi { get; set; }
    public AutomationRule DraftRule { get; set; } = new();
    public List<string> InterpretationSteps { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
}

public sealed class CliCommandRequest
{
    public string Command { get; set; } = string.Empty;
    public List<string> Arguments { get; set; } = new();
}

public sealed class CliCommandResponse
{
    public int ExitCode { get; set; }
    public bool Success { get; set; }
    public string OutputText { get; set; } = string.Empty;
    public string? JsonPayload { get; set; }
}
