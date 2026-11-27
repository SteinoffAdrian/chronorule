using ChronoRule.Core.Models;

namespace ChronoRule.Core.Interfaces;

public interface ICategoryRepository
{
    Task<List<Category>> GetAllAsync(CancellationToken ct = default);
    Task<Category?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<Category?> GetByNameAsync(string name, CancellationToken ct = default);
    Task<long> CreateAsync(Category category, CancellationToken ct = default);
    Task UpdateAsync(Category category, CancellationToken ct = default);
    Task DeleteAsync(long id, long fallbackCategoryId, CancellationToken ct = default);
}

public interface IActivityRepository
{
    Task<DetectedApplication> UpsertApplicationAsync(
        string processName,
        string displayName,
        string executablePath,
        long defaultCategoryId,
        CancellationToken ct = default);

    Task<List<DetectedApplication>> GetApplicationsAsync(CancellationToken ct = default);
    Task UpdateApplicationCategoryAsync(long applicationId, long categoryId, CancellationToken ct = default);
    Task SetApplicationExcludedAsync(long applicationId, bool isExcluded, CancellationToken ct = default);

    Task<long> InsertSessionAsync(ActivitySession session, CancellationToken ct = default);
    Task UpdateSessionAsync(ActivitySession session, CancellationToken ct = default);
    Task<int> RecoverInterruptedSessionsAsync(CancellationToken ct = default);

    Task<List<ActivitySession>> QuerySessionsAsync(
        DateTime startLocal,
        DateTime endLocal,
        long? categoryId = null,
        string? processName = null,
        bool includeIdle = true,
        int limit = 1000,
        CancellationToken ct = default);

    Task<DailyStatsSummary> GetDailyStatsAsync(
        DateTime dateLocal,
        long? categoryId = null,
        string? processName = null,
        bool excludeIdle = true,
        CancellationToken ct = default);

    Task<WeeklyStatsSummary> GetWeeklyStatsAsync(
        DateTime weekStartLocal,
        long? categoryId = null,
        string? processName = null,
        bool excludeIdle = true,
        CancellationToken ct = default);

    // v4 Performance, Privacy & Maintenance
    Task<int> RebuildDailySummariesAsync(DateTime? startLocal = null, DateTime? endLocal = null, CancellationToken ct = default);
    Task<int> DeleteSessionsByRangeAsync(DateTime startLocal, DateTime endLocal, CancellationToken ct = default);
    Task<int> DeleteSessionsByApplicationAsync(long applicationId, CancellationToken ct = default);
    Task<int> ScrubAllWindowTitlesAsync(CancellationToken ct = default);
    Task<MaintenanceResult> ArchiveAndCompactAsync(int olderThanDays, string archiveDir, bool vacuum, CancellationToken ct = default);
    Task<DatabaseStatsInfo> GetDatabaseStatsAsync(CancellationToken ct = default);
    Task<List<DailySummaryBackupRow>> ExportDailySummariesAsync(int maxDays = 3650, CancellationToken ct = default);
    Task<List<ActivitySessionBackupRow>> ExportRecentSessionsAsync(int maxDays = 30, int limit = 5000, CancellationToken ct = default);
    Task<int> MergeDailySummariesAsync(IEnumerable<DailySummaryBackupRow> rows, CancellationToken ct = default);
    Task<int> MergeSessionsAsync(IEnumerable<ActivitySessionBackupRow> rows, CancellationToken ct = default);
}

public interface IRuleRepository
{
    Task<List<AutomationRule>> GetAllAsync(CancellationToken ct = default);
    Task<AutomationRule?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(AutomationRule rule, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
    Task UpdateLastExecutedAsync(Guid id, DateTime executedUtc, DateTime? nextScheduledUtc, CancellationToken ct = default);
}

public interface IExecutionLogRepository
{
    Task InsertAsync(RuleExecutionLog log, CancellationToken ct = default);
    Task<List<RuleExecutionLog>> QueryAsync(
        Guid? ruleId = null,
        ExecutionStatus? status = null,
        int limit = 500,
        CancellationToken ct = default);
    Task DeleteOlderThanAsync(DateTime cutoffUtc, CancellationToken ct = default);
    Task ClearAllAsync(CancellationToken ct = default);
}

public interface IVariableRepository
{
    Task<List<AutomationVariable>> GetAllAsync(CancellationToken ct = default);
    Task<AutomationVariable?> GetByCompositeKeyAsync(string compositeKey, CancellationToken ct = default);
    Task UpsertAsync(AutomationVariable variable, CancellationToken ct = default);
    Task DeleteAsync(string compositeKey, CancellationToken ct = default);
    Task DeleteByRuleAsync(Guid ruleId, CancellationToken ct = default);
    Task<int> ResetDailyVariablesAsync(string newDayKey, CancellationToken ct = default);
}

public interface IContextProfileRepository
{
    Task<List<ContextProfile>> GetAllAsync(CancellationToken ct = default);
    Task<ContextProfile?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task SaveAsync(ContextProfile profile, CancellationToken ct = default);
    Task DeleteAsync(Guid id, CancellationToken ct = default);
}
