using System.Diagnostics;
using System.IO;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class AppHealthService : IAppHealthService
{
    private readonly IActivityRepository _activityRepository;
    private readonly IActivityMonitorService _monitorService;
    private readonly ISettingsService _settingsService;
    private readonly IAppLogger _logger;
    private readonly IPowerStatusProvider? _powerStatusProvider;
    private readonly string _databasePath;

    private TimeSpan _lastTotalCpuTime;
    private DateTime _lastCpuSampleUtc;
    private double _lastCpuPercent;

    public AppHealthService(
        IActivityRepository activityRepository,
        IActivityMonitorService monitorService,
        ISettingsService settingsService,
        IAppLogger logger,
        string databasePath,
        IPowerStatusProvider? powerStatusProvider = null)
    {
        _activityRepository = activityRepository;
        _monitorService = monitorService;
        _settingsService = settingsService;
        _logger = logger;
        _databasePath = databasePath;
        _powerStatusProvider = powerStatusProvider;

        using var proc = Process.GetCurrentProcess();
        _lastTotalCpuTime = proc.TotalProcessorTime;
        _lastCpuSampleUtc = DateTime.UtcNow;
    }

    public async Task<AppHealthSnapshot> CaptureSnapshotAsync(CancellationToken ct = default)
    {
        var dbStats = await _activityRepository.GetDatabaseStatsAsync(ct).ConfigureAwait(false);
        var errors = _logger.GetRecentErrors(10).ToList();
        var power = _powerStatusProvider?.GetPowerState() ?? new SystemPowerState(_monitorService.IsOnBattery, -1);

        double cpuPct = SampleCpuPercent();
        using var proc = Process.GetCurrentProcess();
        double workingSetMb = Math.Round(proc.WorkingSet64 / (1024.0 * 1024.0), 1);
        double managedMb = Math.Round(GC.GetTotalMemory(forceFullCollection: false) / (1024.0 * 1024.0), 1);

        long dbBytes = GetSizeSafe(_databasePath);
        long walBytes = GetSizeSafe(_databasePath + "-wal");

        return new AppHealthSnapshot
        {
            CpuUsagePercent = cpuPct,
            WorkingSetMb = workingSetMb,
            ManagedMemoryMb = managedMb,
            DatabaseSizeBytes = dbBytes,
            WalSizeBytes = walBytes,
            TotalSessionsCount = dbStats.TotalSessionsCount,
            DailySummaryRowsCount = dbStats.DailySummaryRowsCount,
            LastMonitorLatencyMs = _monitorService.LastTickLatencyMs,
            AverageMonitorLatencyMs = _monitorService.AverageTickLatencyMs,
            EventHookActive = _monitorService.IsEventHookActive,
            IsOnBattery = power.IsOnBattery,
            BatteryPercent = power.BatteryPercent,
            PowerSavingActive = _settingsService.Current.PowerSavingMode,
            IsGuestMode = _monitorService.IsGuestMode,
            RecentErrorCount = errors.Count,
            RecentErrors = errors,
            CapturedAtLocal = DateTime.Now
        };
    }

    public Task<MaintenanceResult> CompactDatabaseAsync(CancellationToken ct = default)
    {
        return _activityRepository.ArchiveAndCompactAsync(
            olderThanDays: 0,
            archiveDir: string.Empty,
            vacuum: true,
            ct: ct);
    }

    public Task<MaintenanceResult> ArchiveOldHistoryAsync(CancellationToken ct = default)
    {
        int days = Math.Max(7, _settingsService.Current.AutoArchiveDays);
        var archiveDir = Path.Combine(_settingsService.Current.StorageDirectory, "Archives");
        return _activityRepository.ArchiveAndCompactAsync(
            olderThanDays: days,
            archiveDir: archiveDir,
            vacuum: _settingsService.Current.AutoCompactDatabase,
            ct: ct);
    }

    public int CleanOldLogsAsync(int retentionDays = 14)
    {
        return _logger.CleanupOldLogs(retentionDays);
    }

    private double SampleCpuPercent()
    {
        try
        {
            var nowUtc = DateTime.UtcNow;
            using var proc = Process.GetCurrentProcess();
            var currentCpu = proc.TotalProcessorTime;

            double elapsedMs = (nowUtc - _lastCpuSampleUtc).TotalMilliseconds;
            if (elapsedMs >= 400)
            {
                double cpuMs = (currentCpu - _lastTotalCpuTime).TotalMilliseconds;
                double raw = (cpuMs / (elapsedMs * Math.Max(1, Environment.ProcessorCount))) * 100.0;
                _lastCpuPercent = Math.Round(Math.Clamp(raw, 0.0, 100.0), 2);
                _lastTotalCpuTime = currentCpu;
                _lastCpuSampleUtc = nowUtc;
            }
        }
        catch
        {
        }

        return _lastCpuPercent;
    }

    private static long GetSizeSafe(string path)
    {
        try
        {
            return File.Exists(path) ? new FileInfo(path).Length : 0;
        }
        catch
        {
            return 0;
        }
    }
}
