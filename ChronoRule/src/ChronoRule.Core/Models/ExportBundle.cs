namespace ChronoRule.Core.Models;

public sealed class ExportBundle
{
    public int FormatVersion { get; set; } = 4;
    public DateTime ExportedAtUtc { get; set; } = DateTime.UtcNow;
    public string MachineName { get; set; } = Environment.MachineName;
    public string? ChecksumSha256 { get; set; }
    public AppSettings? Settings { get; set; }
    public List<Category> Categories { get; set; } = new();
    public List<AppCategoryMappingExport> AppMappings { get; set; } = new();
    public List<AutomationRule> Rules { get; set; } = new();
    public List<AutomationVariable> Variables { get; set; } = new();
    public List<DailySummaryBackupRow> DailySummaries { get; set; } = new();
    public List<ActivitySessionBackupRow> RecentSessions { get; set; } = new();
}

public sealed class AppCategoryMappingExport
{
    public string ProcessName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public bool IsExcluded { get; set; }
}

public sealed class DailySummaryBackupRow
{
    public string DateLocal { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string ApplicationName { get; set; } = string.Empty;
    public string CategoryName { get; set; } = "Otros";
    public bool IsIdle { get; set; }
    public long TotalSeconds { get; set; }
    public int SessionCount { get; set; }
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class ActivitySessionBackupRow
{
    public string ProcessName { get; set; } = string.Empty;
    public string ApplicationName { get; set; } = string.Empty;
    public string? WindowTitle { get; set; }
    public string? TabIdentifier { get; set; }
    public DateTime StartTimeUtc { get; set; }
    public DateTime EndTimeUtc { get; set; }
    public long DurationSeconds { get; set; }
    public SessionState State { get; set; }
    public bool IsIdle { get; set; }
}

public sealed class EncryptedBackupEnvelope
{
    public string Magic { get; set; } = "CHRONORULE_BAK_V4";
    public bool IsEncrypted { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public string ChecksumSha256 { get; set; } = string.Empty;
    public string SaltBase64 { get; set; } = string.Empty;
    public string NonceBase64 { get; set; } = string.Empty;
    public string TagBase64 { get; set; } = string.Empty;
    public string PayloadBase64 { get; set; } = string.Empty;
}
