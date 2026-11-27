namespace ChronoRule.Core.Models;

public sealed class AppHealthSnapshot
{
    public double CpuUsagePercent { get; set; }
    public double WorkingSetMb { get; set; }
    public double ManagedMemoryMb { get; set; }
    public long DatabaseSizeBytes { get; set; }
    public long WalSizeBytes { get; set; }
    public long TotalSessionsCount { get; set; }
    public long DailySummaryRowsCount { get; set; }
    public double LastMonitorLatencyMs { get; set; }
    public double AverageMonitorLatencyMs { get; set; }
    public bool EventHookActive { get; set; }
    public bool IsOnBattery { get; set; }
    public int BatteryPercent { get; set; } = -1;
    public bool PowerSavingActive { get; set; }
    public bool IsGuestMode { get; set; }
    public int RecentErrorCount { get; set; }
    public List<string> RecentErrors { get; set; } = new();
    public DateTime CapturedAtLocal { get; set; } = DateTime.Now;

    public double TotalDatabaseMb => Math.Round((DatabaseSizeBytes + WalSizeBytes) / (1024.0 * 1024.0), 2);
}

public sealed class DatabaseStatsInfo
{
    public long TotalSessionsCount { get; set; }
    public long DailySummaryRowsCount { get; set; }
    public DateTime? OldestSessionUtc { get; set; }
    public DateTime? NewestSessionUtc { get; set; }
}

public sealed class MaintenanceResult
{
    public int ArchivedSessionsCount { get; set; }
    public long ReclaimedBytes { get; set; }
    public int DeletedLogFilesCount { get; set; }
    public int RebuiltSummaryDaysCount { get; set; }
    public string? ArchiveFilePath { get; set; }
}

public sealed class BackupPreview
{
    public string FilePath { get; set; } = string.Empty;
    public int FormatVersion { get; set; }
    public bool IsEncrypted { get; set; }
    public bool RequiresPassphrase { get; set; }
    public bool IsChecksumValid { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public string MachineName { get; set; } = string.Empty;
    public int CategoryCount { get; set; }
    public int AppMappingCount { get; set; }
    public int RuleCount { get; set; }
    public int DailySummaryCount { get; set; }
    public int SessionCount { get; set; }
    public bool HasSettings { get; set; }
    public List<string> SecurityWarnings { get; set; } = new();
    public List<string> RuleNames { get; set; } = new();
}

public sealed class BackupRestoreResult
{
    public int RestoredCategories { get; set; }
    public int RestoredMappings { get; set; }
    public int RestoredRules { get; set; }
    public int SkippedRules { get; set; }
    public int RestoredSummaryRows { get; set; }
    public int RestoredSessions { get; set; }
    public bool SettingsRestored { get; set; }
    public string? PreRestoreSafetyBackupPath { get; set; }
}

public sealed class SyncResult
{
    public string SyncFolderPath { get; set; } = string.Empty;
    public int ExportedRules { get; set; }
    public int ImportedRules { get; set; }
    public int MergedCategories { get; set; }
    public int MergedMappings { get; set; }
    public int MergedSummaryRows { get; set; }
    public DateTime SyncedAtUtc { get; set; } = DateTime.UtcNow;
}
