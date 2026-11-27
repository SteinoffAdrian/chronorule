using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Data.Sqlite;

namespace ChronoRule.Core.Persistence;

public sealed class ActivityRepository : IActivityRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public ActivityRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<DetectedApplication> UpsertApplicationAsync(
        string processName,
        string displayName,
        string executablePath,
        long defaultCategoryId,
        CancellationToken ct = default)
    {
        var nowUtc = DateTime.UtcNow.ToString("O");
        var normalizedProcess = processName.Trim();

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using (var upsert = conn.CreateCommand())
        {
            upsert.CommandText = """
                INSERT INTO DetectedApplications (ProcessName, DisplayName, ExecutablePath, CategoryId, FirstSeenUtc, LastSeenUtc, IsExcluded)
                VALUES ($proc, $display, $exe, $catId, $now, $now, 0)
                ON CONFLICT(ProcessName) DO UPDATE SET
                    DisplayName = CASE
                        WHEN length(excluded.DisplayName) > 0 AND DetectedApplications.DisplayName = DetectedApplications.ProcessName
                        THEN excluded.DisplayName
                        ELSE DetectedApplications.DisplayName
                    END,
                    ExecutablePath = CASE
                        WHEN length(excluded.ExecutablePath) > 0
                        THEN excluded.ExecutablePath
                        ELSE DetectedApplications.ExecutablePath
                    END,
                    LastSeenUtc = excluded.LastSeenUtc;
                """;
            upsert.Parameters.AddWithValue("$proc", normalizedProcess);
            upsert.Parameters.AddWithValue("$display", string.IsNullOrWhiteSpace(displayName) ? normalizedProcess : displayName.Trim());
            upsert.Parameters.AddWithValue("$exe", executablePath ?? string.Empty);
            upsert.Parameters.AddWithValue("$catId", defaultCategoryId);
            upsert.Parameters.AddWithValue("$now", nowUtc);
            await upsert.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using var select = conn.CreateCommand();
        select.CommandText = """
            SELECT a.Id, a.ProcessName, a.DisplayName, a.ExecutablePath, a.CategoryId,
                   c.Name, c.ColorHex, a.FirstSeenUtc, a.LastSeenUtc, a.IsExcluded
            FROM DetectedApplications a
            INNER JOIN Categories c ON c.Id = a.CategoryId
            WHERE a.ProcessName = $proc
            LIMIT 1;
            """;
        select.Parameters.AddWithValue("$proc", normalizedProcess);

        await using var reader = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
        if (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return MapDetectedApplication(reader);
        }

        throw new InvalidOperationException($"No se pudo recuperar la aplicación '{normalizedProcess}' tras el upsert.");
    }

    public async Task<List<DetectedApplication>> GetApplicationsAsync(CancellationToken ct = default)
    {
        var list = new List<DetectedApplication>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT a.Id, a.ProcessName, a.DisplayName, a.ExecutablePath, a.CategoryId,
                   c.Name, c.ColorHex, a.FirstSeenUtc, a.LastSeenUtc, a.IsExcluded
            FROM DetectedApplications a
            INNER JOIN Categories c ON c.Id = a.CategoryId
            ORDER BY a.LastSeenUtc DESC;
            """;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(MapDetectedApplication(reader));
        }
        return list;
    }

    public async Task UpdateApplicationCategoryAsync(long applicationId, long categoryId, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE DetectedApplications SET CategoryId = $catId WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$catId", categoryId);
        cmd.Parameters.AddWithValue("$id", applicationId);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task SetApplicationExcludedAsync(long applicationId, bool isExcluded, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE DetectedApplications SET IsExcluded = $excluded WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$excluded", isExcluded ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", applicationId);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<long> InsertSessionAsync(ActivitySession session, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ActivitySessions
                (ApplicationId, WindowTitle, TabIdentifier, StartTimeUtc, EndTimeUtc, DurationSeconds, State, IsIdle)
            VALUES
                ($appId, $title, $tabId, $start, $end, $dur, $state, $idle);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$appId", session.ApplicationId);
        cmd.Parameters.AddWithValue("$title", (object?)session.WindowTitle ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tabId", (object?)session.TabIdentifier ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$start", session.StartTimeUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$end", session.EndTimeUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$dur", Math.Max(0, session.DurationSeconds));
        cmd.Parameters.AddWithValue("$state", (int)session.State);
        cmd.Parameters.AddWithValue("$idle", session.IsIdle ? 1 : 0);

        var id = Convert.ToInt64(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        session.Id = id;

        if (session.DurationSeconds > 0)
        {
            await RefreshDailySummariesRangeInternalAsync(conn, session.StartTimeLocal.Date, session.EndTimeLocal.Date, ct).ConfigureAwait(false);
        }

        return id;
    }

    public async Task UpdateSessionAsync(ActivitySession session, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ActivitySessions
            SET WindowTitle = $title,
                TabIdentifier = $tabId,
                EndTimeUtc = $end,
                DurationSeconds = $dur,
                State = $state
            WHERE Id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", session.Id);
        cmd.Parameters.AddWithValue("$title", (object?)session.WindowTitle ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$tabId", (object?)session.TabIdentifier ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$end", session.EndTimeUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$dur", Math.Max(0, session.DurationSeconds));
        cmd.Parameters.AddWithValue("$state", (int)session.State);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        await RefreshDailySummariesRangeInternalAsync(conn, session.StartTimeLocal.Date, session.EndTimeLocal.Date, ct).ConfigureAwait(false);
    }

    public async Task<int> RecoverInterruptedSessionsAsync(CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        var affectedDates = new HashSet<DateTime>();

        await using (var selectDates = conn.CreateCommand())
        {
            selectDates.CommandText = "SELECT StartTimeUtc, EndTimeUtc FROM ActivitySessions WHERE State = $active;";
            selectDates.Parameters.AddWithValue("$active", (int)SessionState.Active);
            await using var reader = await selectDates.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                var startLocal = ParseUtc(reader.GetString(0)).ToLocalTime().Date;
                var endLocal = ParseUtc(reader.GetString(1)).ToLocalTime().Date;
                for (var d = startLocal; d <= endLocal; d = d.AddDays(1))
                {
                    affectedDates.Add(d);
                }
            }
        }

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE ActivitySessions
            SET State = $recovered,
                DurationSeconds = MAX(DurationSeconds, CAST((julianday(EndTimeUtc) - julianday(StartTimeUtc)) * 86400 AS INTEGER))
            WHERE State = $active;
            """;
        cmd.Parameters.AddWithValue("$recovered", (int)SessionState.InterruptedRecovered);
        cmd.Parameters.AddWithValue("$active", (int)SessionState.Active);
        int count = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        foreach (var day in affectedDates)
        {
            await RefreshDailySummariesRangeInternalAsync(conn, day, day, ct).ConfigureAwait(false);
        }

        return count;
    }

    public async Task<List<ActivitySession>> QuerySessionsAsync(
        DateTime startLocal,
        DateTime endLocal,
        long? categoryId = null,
        string? processName = null,
        bool includeIdle = true,
        int limit = 1000,
        CancellationToken ct = default)
    {
        var startUtc = startLocal.Date.ToUniversalTime();
        var endUtc = endLocal.Date.AddDays(1).ToUniversalTime();

        var results = new List<ActivitySession>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT s.Id, s.ApplicationId, a.ProcessName, a.DisplayName, a.ExecutablePath,
                   s.WindowTitle, a.CategoryId, c.Name, c.ColorHex,
                   s.StartTimeUtc, s.EndTimeUtc, s.DurationSeconds, s.State, s.IsIdle, s.TabIdentifier
            FROM ActivitySessions s
            INNER JOIN DetectedApplications a ON a.Id = s.ApplicationId
            INNER JOIN Categories c ON c.Id = a.CategoryId
            WHERE s.EndTimeUtc > $startUtc AND s.StartTimeUtc < $endUtc
              AND a.IsExcluded = 0
              AND ($catId IS NULL OR a.CategoryId = $catId)
              AND ($proc IS NULL OR LOWER(a.ProcessName) LIKE '%' || LOWER($proc) || '%' OR LOWER(a.DisplayName) LIKE '%' || LOWER($proc) || '%' OR LOWER(COALESCE(s.WindowTitle, '')) LIKE '%' || LOWER($proc) || '%' OR LOWER(COALESCE(s.TabIdentifier, '')) LIKE '%' || LOWER($proc) || '%')
              AND ($includeIdle = 1 OR s.IsIdle = 0)
            ORDER BY s.StartTimeUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$startUtc", startUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$endUtc", endUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$catId", (object?)categoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$proc", string.IsNullOrWhiteSpace(processName) ? DBNull.Value : processName.Trim());
        cmd.Parameters.AddWithValue("$includeIdle", includeIdle ? 1 : 0);
        cmd.Parameters.AddWithValue("$limit", limit);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var rawTitle = reader.IsDBNull(5) ? null : reader.GetString(5);
            var cleanTitle = DataProtectionHelper.UnprotectTitle(rawTitle);

            results.Add(new ActivitySession
            {
                Id = reader.GetInt64(0),
                ApplicationId = reader.GetInt64(1),
                ProcessName = reader.GetString(2),
                ApplicationName = reader.GetString(3),
                ExecutablePath = reader.GetString(4),
                WindowTitle = cleanTitle,
                CategoryId = reader.GetInt64(6),
                CategoryName = reader.GetString(7),
                CategoryColorHex = reader.GetString(8),
                StartTimeUtc = ParseUtc(reader.GetString(9)),
                EndTimeUtc = ParseUtc(reader.GetString(10)),
                DurationSeconds = reader.GetInt64(11),
                State = (SessionState)reader.GetInt32(12),
                IsIdle = reader.GetInt32(13) == 1,
                TabIdentifier = reader.IsDBNull(14) ? null : reader.GetString(14)
            });
        }

        return results;
    }

    public async Task<DailyStatsSummary> GetDailyStatsAsync(
        DateTime dateLocal,
        long? categoryId = null,
        string? processName = null,
        bool excludeIdle = true,
        CancellationToken ct = default)
    {
        var dayLocal = dateLocal.Date;
        var summary = new DailyStatsSummary { DateLocal = dayLocal };

        // Fast path: read precalculated DailyActivitySummaries using primary/date index
        var precalcRows = await QueryDailySummaryRowsAsync(dayLocal, dayLocal, categoryId, processName, ct).ConfigureAwait(false);
        if (precalcRows.Count > 0 || string.IsNullOrWhiteSpace(processName))
        {
            var appTotals = new Dictionary<long, AppUsageStat>();
            var catTotals = new Dictionary<long, CategoryUsageStat>();

            foreach (var row in precalcRows)
            {
                if (row.IsIdle)
                {
                    summary.TotalIdleSeconds += row.TotalSeconds;
                    if (excludeIdle) continue;
                }
                else
                {
                    summary.TotalActiveSeconds += row.TotalSeconds;
                }

                summary.TotalSessions += row.SessionCount;

                if (!appTotals.TryGetValue(row.ApplicationId, out var appStat))
                {
                    appStat = new AppUsageStat
                    {
                        ApplicationId = row.ApplicationId,
                        ProcessName = row.ProcessName,
                        ApplicationName = row.ApplicationName,
                        CategoryId = row.CategoryId,
                        CategoryName = row.CategoryName,
                        CategoryColorHex = row.CategoryColorHex
                    };
                    appTotals[row.ApplicationId] = appStat;
                }
                appStat.TotalSeconds += row.TotalSeconds;
                appStat.SessionCount += row.SessionCount;

                if (!catTotals.TryGetValue(row.CategoryId, out var catStat))
                {
                    catStat = new CategoryUsageStat
                    {
                        CategoryId = row.CategoryId,
                        CategoryName = row.CategoryName,
                        ColorHex = row.CategoryColorHex
                    };
                    catTotals[row.CategoryId] = catStat;
                }
                catStat.TotalSeconds += row.TotalSeconds;
                catStat.SessionCount += row.SessionCount;
            }

            FinalizePercentages(summary, appTotals, catTotals);
            return summary;
        }

        // Detailed fallback when user searches by window title/tab id substring
        return await ComputeDailyStatsFromRawSessionsAsync(dayLocal, categoryId, processName, excludeIdle, ct).ConfigureAwait(false);
    }

    public async Task<WeeklyStatsSummary> GetWeeklyStatsAsync(
        DateTime weekStartLocal,
        long? categoryId = null,
        string? processName = null,
        bool excludeIdle = true,
        CancellationToken ct = default)
    {
        var start = weekStartLocal.Date;
        var end = start.AddDays(6);

        var summary = new WeeklyStatsSummary
        {
            WeekStartLocal = start,
            WeekEndLocal = end
        };

        var appTotals = new Dictionary<long, AppUsageStat>();
        var catTotals = new Dictionary<long, CategoryUsageStat>();
        var culture = Localization.LocalizationManager.GetCulture();

        // Batch query 14 days (current + previous week) from precalculated DailyActivitySummaries in ONE SQLite round-trip
        var prevStart = start.AddDays(-7);
        var batchRows = await QueryDailySummaryRowsAsync(prevStart, end, categoryId, processName, ct).ConfigureAwait(false);

        if (batchRows.Count > 0 || string.IsNullOrWhiteSpace(processName))
        {
            var rowsByDate = batchRows
                .GroupBy(r => r.DateLocal)
                .ToDictionary(g => g.Key, g => g.ToList());

            long prevWeekActive = 0;
            for (int i = 0; i < 7; i++)
            {
                var prevDayKey = prevStart.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (rowsByDate.TryGetValue(prevDayKey, out var prevDayRows))
                {
                    prevWeekActive += prevDayRows.Where(r => !r.IsIdle).Sum(r => r.TotalSeconds);
                }
            }
            summary.PreviousWeekActiveSeconds = prevWeekActive;

            for (int i = 0; i < 7; i++)
            {
                var day = start.AddDays(i);
                var dayKey = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                long dayActive = 0;
                long dayIdle = 0;
                int daySessions = 0;

                if (rowsByDate.TryGetValue(dayKey, out var dayRows))
                {
                    foreach (var row in dayRows)
                    {
                        if (row.IsIdle)
                        {
                            dayIdle += row.TotalSeconds;
                            if (excludeIdle) continue;
                        }
                        else
                        {
                            dayActive += row.TotalSeconds;
                        }

                        daySessions += row.SessionCount;

                        if (!appTotals.TryGetValue(row.ApplicationId, out var agg))
                        {
                            agg = new AppUsageStat
                            {
                                ApplicationId = row.ApplicationId,
                                ProcessName = row.ProcessName,
                                ApplicationName = row.ApplicationName,
                                CategoryId = row.CategoryId,
                                CategoryName = row.CategoryName,
                                CategoryColorHex = row.CategoryColorHex
                            };
                            appTotals[row.ApplicationId] = agg;
                        }
                        agg.TotalSeconds += row.TotalSeconds;
                        agg.SessionCount += row.SessionCount;

                        if (!catTotals.TryGetValue(row.CategoryId, out var aggCat))
                        {
                            aggCat = new CategoryUsageStat
                            {
                                CategoryId = row.CategoryId,
                                CategoryName = row.CategoryName,
                                ColorHex = row.CategoryColorHex
                            };
                            catTotals[row.CategoryId] = aggCat;
                        }
                        aggCat.TotalSeconds += row.TotalSeconds;
                        aggCat.SessionCount += row.SessionCount;
                    }
                }

                summary.TotalActiveSeconds += dayActive;
                summary.TotalIdleSeconds += dayIdle;
                summary.DailyBreakdown.Add(new DailyComparisonPoint
                {
                    DateLocal = day,
                    DayLabel = culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek).ToUpperInvariant(),
                    ActiveSeconds = dayActive,
                    IdleSeconds = dayIdle,
                    SessionCount = daySessions
                });
            }

            summary.TrendPercentage = prevWeekActive > 0
                ? Math.Round((summary.TotalActiveSeconds - prevWeekActive) * 100.0 / prevWeekActive, 1)
                : (summary.TotalActiveSeconds > 0 ? 100.0 : 0.0);

            long denom = Math.Max(1, appTotals.Values.Sum(x => x.TotalSeconds));
            foreach (var app in appTotals.Values)
            {
                app.Percentage = Math.Round(app.TotalSeconds * 100.0 / denom, 1);
            }
            foreach (var cat in catTotals.Values)
            {
                cat.Percentage = Math.Round(cat.TotalSeconds * 100.0 / denom, 1);
            }

            summary.TopApplications = appTotals.Values.OrderByDescending(a => a.TotalSeconds).ToList();
            summary.CategoryDistribution = catTotals.Values.OrderByDescending(c => c.TotalSeconds).ToList();
            return summary;
        }

        // Window-title filter fallback
        for (int i = 0; i < 7; i++)
        {
            var day = start.AddDays(i);
            var daily = await ComputeDailyStatsFromRawSessionsAsync(day, categoryId, processName, excludeIdle, ct).ConfigureAwait(false);
            summary.TotalActiveSeconds += daily.TotalActiveSeconds;
            summary.TotalIdleSeconds += daily.TotalIdleSeconds;
            summary.DailyBreakdown.Add(new DailyComparisonPoint
            {
                DateLocal = day,
                DayLabel = culture.DateTimeFormat.GetAbbreviatedDayName(day.DayOfWeek).ToUpperInvariant(),
                ActiveSeconds = daily.TotalActiveSeconds,
                IdleSeconds = daily.TotalIdleSeconds,
                SessionCount = daily.TotalSessions
            });
            MergeStatsInto(daily, appTotals, catTotals);
        }

        long prevRaw = 0;
        for (int i = 0; i < 7; i++)
        {
            var prevDaily = await ComputeDailyStatsFromRawSessionsAsync(prevStart.AddDays(i), categoryId, processName, excludeIdle, ct).ConfigureAwait(false);
            prevRaw += prevDaily.TotalActiveSeconds;
        }
        summary.PreviousWeekActiveSeconds = prevRaw;
        summary.TrendPercentage = prevRaw > 0
            ? Math.Round((summary.TotalActiveSeconds - prevRaw) * 100.0 / prevRaw, 1)
            : (summary.TotalActiveSeconds > 0 ? 100.0 : 0.0);

        long totalDenom = Math.Max(1, appTotals.Values.Sum(x => x.TotalSeconds));
        foreach (var app in appTotals.Values) app.Percentage = Math.Round(app.TotalSeconds * 100.0 / totalDenom, 1);
        foreach (var cat in catTotals.Values) cat.Percentage = Math.Round(cat.TotalSeconds * 100.0 / totalDenom, 1);
        summary.TopApplications = appTotals.Values.OrderByDescending(a => a.TotalSeconds).ToList();
        summary.CategoryDistribution = catTotals.Values.OrderByDescending(c => c.TotalSeconds).ToList();
        return summary;
    }

    public async Task<int> RebuildDailySummariesAsync(DateTime? startLocal = null, DateTime? endLocal = null, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        var minDate = startLocal?.Date;
        var maxDate = endLocal?.Date;

        if (!minDate.HasValue || !maxDate.HasValue)
        {
            await using var boundsCmd = conn.CreateCommand();
            boundsCmd.CommandText = "SELECT MIN(StartTimeUtc), MAX(EndTimeUtc) FROM ActivitySessions;";
            await using var reader = await boundsCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false) && !reader.IsDBNull(0) && !reader.IsDBNull(1))
            {
                minDate ??= ParseUtc(reader.GetString(0)).ToLocalTime().Date;
                maxDate ??= ParseUtc(reader.GetString(1)).ToLocalTime().Date;
            }
        }

        if (!minDate.HasValue || !maxDate.HasValue || maxDate < minDate)
        {
            return 0;
        }

        return await RefreshDailySummariesRangeInternalAsync(conn, minDate.Value, maxDate.Value, ct).ConfigureAwait(false);
    }

    public async Task<int> DeleteSessionsByRangeAsync(DateTime startLocal, DateTime endLocal, CancellationToken ct = default)
    {
        var startDay = startLocal.Date;
        var endDay = endLocal.Date < startDay ? startDay : endLocal.Date;
        var startUtc = startDay.ToUniversalTime();
        var endUtc = endDay.AddDays(1).ToUniversalTime();

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        int deleted;

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM ActivitySessions WHERE EndTimeUtc > $startUtc AND StartTimeUtc < $endUtc;";
            cmd.Parameters.AddWithValue("$startUtc", startUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$endUtc", endUtc.ToString("O"));
            deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        // Also clear archived summaries strictly inside the user-selected range so selective privacy deletion is complete
        await using (var sumCmd = conn.CreateCommand())
        {
            sumCmd.CommandText = "DELETE FROM DailyActivitySummaries WHERE DateLocal >= $d1 AND DateLocal <= $d2;";
            sumCmd.Parameters.AddWithValue("$d1", startDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            sumCmd.Parameters.AddWithValue("$d2", endDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await sumCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await RefreshDailySummariesRangeInternalAsync(conn, startDay, endDay, ct).ConfigureAwait(false);
        return deleted;
    }

    public async Task<int> DeleteSessionsByApplicationAsync(long applicationId, CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        int deleted;

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "DELETE FROM ActivitySessions WHERE ApplicationId = $appId;";
            cmd.Parameters.AddWithValue("$appId", applicationId);
            deleted = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        await using (var sumCmd = conn.CreateCommand())
        {
            sumCmd.CommandText = "DELETE FROM DailyActivitySummaries WHERE ApplicationId = $appId;";
            sumCmd.Parameters.AddWithValue("$appId", applicationId);
            await sumCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        return deleted;
    }

    public async Task<int> ScrubAllWindowTitlesAsync(CancellationToken ct = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE ActivitySessions SET WindowTitle = NULL WHERE WindowTitle IS NOT NULL;";
        return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<MaintenanceResult> ArchiveAndCompactAsync(int olderThanDays, string archiveDir, bool vacuum, CancellationToken ct = default)
    {
        var result = new MaintenanceResult();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);

        long sizeBefore = GetFileSizeSafe(_connectionFactory.DatabasePath);

        if (olderThanDays > 0)
        {
            var cutoffLocal = DateTime.Today.AddDays(-olderThanDays);
            var cutoffUtc = cutoffLocal.ToUniversalTime();
            var cutoffIso = cutoffUtc.ToString("O");
            var cutoffDayKey = cutoffLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            // Find dates to roll up before deleting raw rows
            var rowsToArchive = new List<ActivitySessionBackupRow>();
            DateTime? minArchivedDate = null;

            await using (var selCmd = conn.CreateCommand())
            {
                selCmd.CommandText = """
                    SELECT a.ProcessName, a.DisplayName, s.WindowTitle, s.TabIdentifier,
                           s.StartTimeUtc, s.EndTimeUtc, s.DurationSeconds, s.State, s.IsIdle
                    FROM ActivitySessions s
                    INNER JOIN DetectedApplications a ON a.Id = s.ApplicationId
                    WHERE s.EndTimeUtc < $cutoff AND s.State != $active;
                    """;
                selCmd.Parameters.AddWithValue("$cutoff", cutoffIso);
                selCmd.Parameters.AddWithValue("$active", (int)SessionState.Active);

                await using var reader = await selCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await reader.ReadAsync(ct).ConfigureAwait(false))
                {
                    var sUtc = ParseUtc(reader.GetString(4));
                    var dLocal = sUtc.ToLocalTime().Date;
                    if (!minArchivedDate.HasValue || dLocal < minArchivedDate.Value) minArchivedDate = dLocal;

                    rowsToArchive.Add(new ActivitySessionBackupRow
                    {
                        ProcessName = reader.GetString(0),
                        ApplicationName = reader.GetString(1),
                        WindowTitle = reader.IsDBNull(2) ? null : reader.GetString(2),
                        TabIdentifier = reader.IsDBNull(3) ? null : reader.GetString(3),
                        StartTimeUtc = sUtc,
                        EndTimeUtc = ParseUtc(reader.GetString(5)),
                        DurationSeconds = reader.GetInt64(6),
                        State = (SessionState)reader.GetInt32(7),
                        IsIdle = reader.GetInt32(8) == 1
                    });
                }
            }

            if (rowsToArchive.Count > 0)
            {
                // Ensure summaries exist for every affected day before deleting raw sessions
                if (minArchivedDate.HasValue)
                {
                    await RefreshDailySummariesRangeInternalAsync(conn, minArchivedDate.Value, cutoffLocal.AddDays(-1), ct).ConfigureAwait(false);
                    result.RebuiltSummaryDaysCount = Math.Max(1, (cutoffLocal - minArchivedDate.Value).Days);
                }

                // Mark pre-cutoff daily summaries as archived so future rebuilds preserve them permanently
                await using (var markCmd = conn.CreateCommand())
                {
                    markCmd.CommandText = "UPDATE DailyActivitySummaries SET IsArchivedDay = 1 WHERE DateLocal < $cutoffDay;";
                    markCmd.Parameters.AddWithValue("$cutoffDay", cutoffDayKey);
                    await markCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                // Save compressed archive snapshot in StorageDirectory/Archives
                if (!string.IsNullOrWhiteSpace(archiveDir))
                {
                    Directory.CreateDirectory(archiveDir);
                    var archivePath = Path.Combine(archiveDir, $"archive-before-{cutoffDayKey}-{DateTime.UtcNow:yyyyMMddHHmmss}.json.gz");
                    var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(rowsToArchive, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                    await using (var fs = File.Create(archivePath))
                    await using (var gz = new GZipStream(fs, CompressionLevel.Optimal))
                    {
                        await gz.WriteAsync(jsonBytes, ct).ConfigureAwait(false);
                    }
                    result.ArchiveFilePath = archivePath;
                }

                // Delete archived raw rows
                await using (var delCmd = conn.CreateCommand())
                {
                    delCmd.CommandText = "DELETE FROM ActivitySessions WHERE EndTimeUtc < $cutoff AND State != $active;";
                    delCmd.Parameters.AddWithValue("$cutoff", cutoffIso);
                    delCmd.Parameters.AddWithValue("$active", (int)SessionState.Active);
                    result.ArchivedSessionsCount = await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await using (var batchCmd = conn.CreateCommand())
                {
                    batchCmd.CommandText = """
                        INSERT INTO ArchiveBatches (CutoffDateLocal, ArchivedSessionsCount, ArchiveFilePath, CreatedAtUtc)
                        VALUES ($cutoff, $cnt, $path, $now);
                        """;
                    batchCmd.Parameters.AddWithValue("$cutoff", cutoffDayKey);
                    batchCmd.Parameters.AddWithValue("$cnt", result.ArchivedSessionsCount);
                    batchCmd.Parameters.AddWithValue("$path", (object?)result.ArchiveFilePath ?? DBNull.Value);
                    batchCmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
                    await batchCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }
        }

        if (vacuum)
        {
            await using var walCmd = conn.CreateCommand();
            walCmd.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); VACUUM;";
            await walCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        long sizeAfter = GetFileSizeSafe(_connectionFactory.DatabasePath);
        result.ReclaimedBytes = Math.Max(0, sizeBefore - sizeAfter);
        return result;
    }

    public async Task<DatabaseStatsInfo> GetDatabaseStatsAsync(CancellationToken ct = default)
    {
        var info = new DatabaseStatsInfo();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT COUNT(*), MIN(StartTimeUtc), MAX(EndTimeUtc)
                FROM ActivitySessions;
                """;
            await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                info.TotalSessionsCount = reader.GetInt64(0);
                if (!reader.IsDBNull(1)) info.OldestSessionUtc = ParseUtc(reader.GetString(1));
                if (!reader.IsDBNull(2)) info.NewestSessionUtc = ParseUtc(reader.GetString(2));
            }
        }

        await using (var sumCmd = conn.CreateCommand())
        {
            sumCmd.CommandText = "SELECT COUNT(*) FROM DailyActivitySummaries;";
            info.DailySummaryRowsCount = Convert.ToInt64(await sumCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
        }

        return info;
    }

    public async Task<List<DailySummaryBackupRow>> ExportDailySummariesAsync(int maxDays = 3650, CancellationToken ct = default)
    {
        var list = new List<DailySummaryBackupRow>();
        var cutoff = DateTime.Today.AddDays(-Math.Max(1, maxDays)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT d.DateLocal, a.ProcessName, a.DisplayName, c.Name, d.IsIdle, d.TotalSeconds, d.SessionCount, d.UpdatedAtUtc
            FROM DailyActivitySummaries d
            INNER JOIN DetectedApplications a ON a.Id = d.ApplicationId
            INNER JOIN Categories c ON c.Id = a.CategoryId
            WHERE d.DateLocal >= $cutoff
            ORDER BY d.DateLocal DESC;
            """;
        cmd.Parameters.AddWithValue("$cutoff", cutoff);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new DailySummaryBackupRow
            {
                DateLocal = reader.GetString(0),
                ProcessName = reader.GetString(1),
                ApplicationName = reader.GetString(2),
                CategoryName = reader.GetString(3),
                IsIdle = reader.GetInt32(4) == 1,
                TotalSeconds = reader.GetInt64(5),
                SessionCount = reader.GetInt32(6),
                UpdatedAtUtc = ParseUtc(reader.GetString(7))
            });
        }
        return list;
    }

    public async Task<List<ActivitySessionBackupRow>> ExportRecentSessionsAsync(int maxDays = 30, int limit = 5000, CancellationToken ct = default)
    {
        var list = new List<ActivitySessionBackupRow>();
        var cutoffUtc = DateTime.Today.AddDays(-Math.Max(1, maxDays)).ToUniversalTime().ToString("O");

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT a.ProcessName, a.DisplayName, s.WindowTitle, s.TabIdentifier,
                   s.StartTimeUtc, s.EndTimeUtc, s.DurationSeconds, s.State, s.IsIdle
            FROM ActivitySessions s
            INNER JOIN DetectedApplications a ON a.Id = s.ApplicationId
            WHERE s.EndTimeUtc >= $cutoff
            ORDER BY s.StartTimeUtc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$cutoff", cutoffUtc);
        cmd.Parameters.AddWithValue("$limit", limit);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var rawTitle = reader.IsDBNull(2) ? null : reader.GetString(2);
            list.Add(new ActivitySessionBackupRow
            {
                ProcessName = reader.GetString(0),
                ApplicationName = reader.GetString(1),
                WindowTitle = DataProtectionHelper.UnprotectTitle(rawTitle),
                TabIdentifier = reader.IsDBNull(3) ? null : reader.GetString(3),
                StartTimeUtc = ParseUtc(reader.GetString(4)),
                EndTimeUtc = ParseUtc(reader.GetString(5)),
                DurationSeconds = reader.GetInt64(6),
                State = (SessionState)reader.GetInt32(7),
                IsIdle = reader.GetInt32(8) == 1
            });
        }
        return list;
    }

    public async Task<int> MergeDailySummariesAsync(IEnumerable<DailySummaryBackupRow> rows, CancellationToken ct = default)
    {
        var rowList = rows.ToList();
        if (rowList.Count == 0) return 0;

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        var defaultCatId = await GetDefaultCategoryIdAsync(conn, ct).ConfigureAwait(false);
        int merged = 0;

        foreach (var row in rowList)
        {
            if (string.IsNullOrWhiteSpace(row.ProcessName) || string.IsNullOrWhiteSpace(row.DateLocal)) continue;
            var app = await UpsertApplicationAsync(row.ProcessName, row.ApplicationName, string.Empty, defaultCatId, ct).ConfigureAwait(false);

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO DailyActivitySummaries (DateLocal, ApplicationId, IsIdle, TotalSeconds, SessionCount, IsArchivedDay, UpdatedAtUtc)
                VALUES ($date, $appId, $idle, $secs, $cnt, 1, $now)
                ON CONFLICT(DateLocal, ApplicationId, IsIdle) DO UPDATE SET
                    TotalSeconds = MAX(DailyActivitySummaries.TotalSeconds, excluded.TotalSeconds),
                    SessionCount = MAX(DailyActivitySummaries.SessionCount, excluded.SessionCount),
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;
            cmd.Parameters.AddWithValue("$date", row.DateLocal);
            cmd.Parameters.AddWithValue("$appId", app.Id);
            cmd.Parameters.AddWithValue("$idle", row.IsIdle ? 1 : 0);
            cmd.Parameters.AddWithValue("$secs", Math.Max(0, row.TotalSeconds));
            cmd.Parameters.AddWithValue("$cnt", Math.Max(0, row.SessionCount));
            cmd.Parameters.AddWithValue("$now", DateTime.UtcNow.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            merged++;
        }

        return merged;
    }

    public async Task<int> MergeSessionsAsync(IEnumerable<ActivitySessionBackupRow> rows, CancellationToken ct = default)
    {
        var rowList = rows.ToList();
        if (rowList.Count == 0) return 0;

        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        var defaultCatId = await GetDefaultCategoryIdAsync(conn, ct).ConfigureAwait(false);
        int merged = 0;

        foreach (var row in rowList)
        {
            if (string.IsNullOrWhiteSpace(row.ProcessName)) continue;
            var app = await UpsertApplicationAsync(row.ProcessName, row.ApplicationName, string.Empty, defaultCatId, ct).ConfigureAwait(false);

            // Avoid duplicate session import when StartTimeUtc + ApplicationId already exists
            await using (var checkCmd = conn.CreateCommand())
            {
                checkCmd.CommandText = "SELECT COUNT(*) FROM ActivitySessions WHERE ApplicationId = $appId AND StartTimeUtc = $start;";
                checkCmd.Parameters.AddWithValue("$appId", app.Id);
                checkCmd.Parameters.AddWithValue("$start", row.StartTimeUtc.ToString("O"));
                long exists = Convert.ToInt64(await checkCmd.ExecuteScalarAsync(ct).ConfigureAwait(false));
                if (exists > 0) continue;
            }

            await using var insCmd = conn.CreateCommand();
            insCmd.CommandText = """
                INSERT INTO ActivitySessions (ApplicationId, WindowTitle, TabIdentifier, StartTimeUtc, EndTimeUtc, DurationSeconds, State, IsIdle)
                VALUES ($appId, $title, $tabId, $start, $end, $dur, $state, $idle);
                """;
            insCmd.Parameters.AddWithValue("$appId", app.Id);
            insCmd.Parameters.AddWithValue("$title", (object?)row.WindowTitle ?? DBNull.Value);
            insCmd.Parameters.AddWithValue("$tabId", (object?)row.TabIdentifier ?? DBNull.Value);
            insCmd.Parameters.AddWithValue("$start", row.StartTimeUtc.ToString("O"));
            insCmd.Parameters.AddWithValue("$end", row.EndTimeUtc.ToString("O"));
            insCmd.Parameters.AddWithValue("$dur", Math.Max(0, row.DurationSeconds));
            insCmd.Parameters.AddWithValue("$state", (int)row.State);
            insCmd.Parameters.AddWithValue("$idle", row.IsIdle ? 1 : 0);
            await insCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            merged++;
        }

        if (merged > 0)
        {
            var minDay = rowList.Min(r => r.StartTimeUtc.ToLocalTime().Date);
            var maxDay = rowList.Max(r => r.EndTimeUtc.ToLocalTime().Date);
            await RefreshDailySummariesRangeInternalAsync(conn, minDay, maxDay, ct).ConfigureAwait(false);
        }

        return merged;
    }

    private sealed record DailySummaryRow(
        string DateLocal,
        long ApplicationId,
        string ProcessName,
        string ApplicationName,
        long CategoryId,
        string CategoryName,
        string CategoryColorHex,
        bool IsIdle,
        long TotalSeconds,
        int SessionCount);

    private async Task<List<DailySummaryRow>> QueryDailySummaryRowsAsync(
        DateTime startLocal,
        DateTime endLocal,
        long? categoryId,
        string? processName,
        CancellationToken ct)
    {
        var list = new List<DailySummaryRow>();
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT d.DateLocal, d.ApplicationId, a.ProcessName, a.DisplayName,
                   a.CategoryId, c.Name, c.ColorHex, d.IsIdle, d.TotalSeconds, d.SessionCount
            FROM DailyActivitySummaries d
            INNER JOIN DetectedApplications a ON a.Id = d.ApplicationId
            INNER JOIN Categories c ON c.Id = a.CategoryId
            WHERE d.DateLocal >= $d1 AND d.DateLocal <= $d2
              AND a.IsExcluded = 0
              AND ($catId IS NULL OR a.CategoryId = $catId)
              AND ($proc IS NULL OR LOWER(a.ProcessName) LIKE '%' || LOWER($proc) || '%' OR LOWER(a.DisplayName) LIKE '%' || LOWER($proc) || '%');
            """;
        cmd.Parameters.AddWithValue("$d1", startLocal.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$d2", endLocal.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        cmd.Parameters.AddWithValue("$catId", (object?)categoryId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$proc", string.IsNullOrWhiteSpace(processName) ? DBNull.Value : processName.Trim());

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new DailySummaryRow(
                reader.GetString(0),
                reader.GetInt64(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetInt64(4),
                reader.GetString(5),
                reader.GetString(6),
                reader.GetInt32(7) == 1,
                reader.GetInt64(8),
                reader.GetInt32(9)));
        }

        return list;
    }

    private async Task<DailyStatsSummary> ComputeDailyStatsFromRawSessionsAsync(
        DateTime dayStartLocal,
        long? categoryId,
        string? processName,
        bool excludeIdle,
        CancellationToken ct)
    {
        var dayEndLocal = dayStartLocal.AddDays(1);
        var sessions = await QuerySessionsAsync(dayStartLocal, dayStartLocal, categoryId, processName, includeIdle: true, limit: 50000, ct)
            .ConfigureAwait(false);

        var startUtc = dayStartLocal.ToUniversalTime();
        var endUtc = dayEndLocal.ToUniversalTime();

        var summary = new DailyStatsSummary { DateLocal = dayStartLocal };
        var appTotals = new Dictionary<long, AppUsageStat>();
        var catTotals = new Dictionary<long, CategoryUsageStat>();

        foreach (var session in sessions)
        {
            long clippedSeconds = ComputeClippedSeconds(session, startUtc, endUtc);
            if (clippedSeconds <= 0) continue;

            if (session.IsIdle)
            {
                summary.TotalIdleSeconds += clippedSeconds;
                if (excludeIdle) continue;
            }
            else
            {
                summary.TotalActiveSeconds += clippedSeconds;
            }

            summary.TotalSessions++;

            if (!appTotals.TryGetValue(session.ApplicationId, out var appStat))
            {
                appStat = new AppUsageStat
                {
                    ApplicationId = session.ApplicationId,
                    ProcessName = session.ProcessName,
                    ApplicationName = session.ApplicationName,
                    CategoryId = session.CategoryId,
                    CategoryName = session.CategoryName,
                    CategoryColorHex = session.CategoryColorHex
                };
                appTotals[session.ApplicationId] = appStat;
            }
            appStat.TotalSeconds += clippedSeconds;
            appStat.SessionCount++;

            if (!catTotals.TryGetValue(session.CategoryId, out var catStat))
            {
                catStat = new CategoryUsageStat
                {
                    CategoryId = session.CategoryId,
                    CategoryName = session.CategoryName,
                    ColorHex = session.CategoryColorHex
                };
                catTotals[session.CategoryId] = catStat;
            }
            catStat.TotalSeconds += clippedSeconds;
            catStat.SessionCount++;
        }

        FinalizePercentages(summary, appTotals, catTotals);
        return summary;
    }

    private async Task<int> RefreshDailySummariesRangeInternalAsync(
        SqliteConnection conn,
        DateTime startDayLocal,
        DateTime endDayLocal,
        CancellationToken ct)
    {
        var startDay = startDayLocal.Date;
        var endDay = endDayLocal.Date < startDay ? startDay : endDayLocal.Date;
        var rangeStartUtc = startDay.ToUniversalTime();
        var rangeEndUtc = endDay.AddDays(1).ToUniversalTime();

        var sessions = new List<(long AppId, bool IsIdle, DateTime StartUtc, DateTime EndUtc)>();
        await using (var select = conn.CreateCommand())
        {
            select.CommandText = """
                SELECT ApplicationId, IsIdle, StartTimeUtc, EndTimeUtc
                FROM ActivitySessions
                WHERE EndTimeUtc > $s AND StartTimeUtc < $e AND DurationSeconds > 0;
                """;
            select.Parameters.AddWithValue("$s", rangeStartUtc.ToString("O"));
            select.Parameters.AddWithValue("$e", rangeEndUtc.ToString("O"));
            await using var reader = await select.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                sessions.Add((
                    reader.GetInt64(0),
                    reader.GetInt32(1) == 1,
                    ParseUtc(reader.GetString(2)),
                    ParseUtc(reader.GetString(3))));
            }
        }

        // Preserve archived day rollups untouched when rebuilding ranges
        var archivedDays = new HashSet<string>(StringComparer.Ordinal);
        await using (var archCheck = conn.CreateCommand())
        {
            archCheck.CommandText = """
                SELECT DISTINCT DateLocal FROM DailyActivitySummaries
                WHERE DateLocal >= $d1 AND DateLocal <= $d2 AND IsArchivedDay = 1;
                """;
            archCheck.Parameters.AddWithValue("$d1", startDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            archCheck.Parameters.AddWithValue("$d2", endDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await using var reader = await archCheck.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                archivedDays.Add(reader.GetString(0));
            }
        }

        var buckets = new Dictionary<(string DateKey, long AppId, bool IsIdle), (long Seconds, int Count)>();
        for (var day = startDay; day <= endDay; day = day.AddDays(1))
        {
            var dayKey = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (archivedDays.Contains(dayKey)) continue;

            var dayStartUtc = day.ToUniversalTime();
            var dayEndUtc = day.AddDays(1).ToUniversalTime();

            foreach (var s in sessions)
            {
                var effStart = s.StartUtc > dayStartUtc ? s.StartUtc : dayStartUtc;
                var effEnd = s.EndUtc < dayEndUtc ? s.EndUtc : dayEndUtc;
                if (effEnd <= effStart) continue;

                long secs = Math.Max(1, (long)Math.Round((effEnd - effStart).TotalSeconds));
                var key = (dayKey, s.AppId, s.IsIdle);
                buckets.TryGetValue(key, out var acc);
                buckets[key] = (acc.Seconds + secs, acc.Count + 1);
            }
        }

        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
        await using (var delCmd = conn.CreateCommand())
        {
            delCmd.Transaction = tx;
            delCmd.CommandText = "DELETE FROM DailyActivitySummaries WHERE DateLocal >= $d1 AND DateLocal <= $d2 AND IsArchivedDay = 0;";
            delCmd.Parameters.AddWithValue("$d1", startDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            delCmd.Parameters.AddWithValue("$d2", endDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            await delCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }

        string nowIso = DateTime.UtcNow.ToString("O");
        await using (var insCmd = conn.CreateCommand())
        {
            insCmd.Transaction = tx;
            insCmd.CommandText = """
                INSERT OR REPLACE INTO DailyActivitySummaries
                    (DateLocal, ApplicationId, IsIdle, TotalSeconds, SessionCount, IsArchivedDay, UpdatedAtUtc)
                VALUES ($date, $appId, $idle, $secs, $cnt, 0, $now);
                """;
            var pDate = insCmd.Parameters.Add("$date", SqliteType.Text);
            var pApp = insCmd.Parameters.Add("$appId", SqliteType.Integer);
            var pIdle = insCmd.Parameters.Add("$idle", SqliteType.Integer);
            var pSecs = insCmd.Parameters.Add("$secs", SqliteType.Integer);
            var pCnt = insCmd.Parameters.Add("$cnt", SqliteType.Integer);
            insCmd.Parameters.AddWithValue("$now", nowIso);

            foreach (var kv in buckets)
            {
                pDate.Value = kv.Key.DateKey;
                pApp.Value = kv.Key.AppId;
                pIdle.Value = kv.Key.IsIdle ? 1 : 0;
                pSecs.Value = kv.Value.Seconds;
                pCnt.Value = kv.Value.Count;
                await insCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
        }

        await tx.CommitAsync(ct).ConfigureAwait(false);
        return (endDay - startDay).Days + 1;
    }

    private static async Task<long> GetDefaultCategoryIdAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id FROM Categories ORDER BY IsDefault DESC, SortOrder ASC LIMIT 1;";
        var obj = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return obj is null or DBNull ? 1 : Convert.ToInt64(obj);
    }

    private static void FinalizePercentages(
        DailyStatsSummary summary,
        Dictionary<long, AppUsageStat> appTotals,
        Dictionary<long, CategoryUsageStat> catTotals)
    {
        long totalDenominator = Math.Max(1, appTotals.Values.Sum(x => x.TotalSeconds));
        foreach (var app in appTotals.Values)
        {
            app.Percentage = Math.Round(app.TotalSeconds * 100.0 / totalDenominator, 1);
        }
        foreach (var cat in catTotals.Values)
        {
            cat.Percentage = Math.Round(cat.TotalSeconds * 100.0 / totalDenominator, 1);
        }

        summary.TopApplications = appTotals.Values.OrderByDescending(a => a.TotalSeconds).ToList();
        summary.CategoryDistribution = catTotals.Values.OrderByDescending(c => c.TotalSeconds).ToList();
    }

    private static void MergeStatsInto(
        DailyStatsSummary daily,
        Dictionary<long, AppUsageStat> appTotals,
        Dictionary<long, CategoryUsageStat> catTotals)
    {
        foreach (var app in daily.TopApplications)
        {
            if (!appTotals.TryGetValue(app.ApplicationId, out var agg))
            {
                agg = new AppUsageStat
                {
                    ApplicationId = app.ApplicationId,
                    ProcessName = app.ProcessName,
                    ApplicationName = app.ApplicationName,
                    CategoryId = app.CategoryId,
                    CategoryName = app.CategoryName,
                    CategoryColorHex = app.CategoryColorHex
                };
                appTotals[app.ApplicationId] = agg;
            }
            agg.TotalSeconds += app.TotalSeconds;
            agg.SessionCount += app.SessionCount;
        }

        foreach (var cat in daily.CategoryDistribution)
        {
            if (!catTotals.TryGetValue(cat.CategoryId, out var aggCat))
            {
                aggCat = new CategoryUsageStat
                {
                    CategoryId = cat.CategoryId,
                    CategoryName = cat.CategoryName,
                    ColorHex = cat.ColorHex
                };
                catTotals[cat.CategoryId] = aggCat;
            }
            aggCat.TotalSeconds += cat.TotalSeconds;
            aggCat.SessionCount += cat.SessionCount;
        }
    }

    private static long GetFileSizeSafe(string path)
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

    private static long ComputeClippedSeconds(ActivitySession session, DateTime windowStartUtc, DateTime windowEndUtc)
    {
        var effectiveStart = session.StartTimeUtc > windowStartUtc ? session.StartTimeUtc : windowStartUtc;
        var effectiveEnd = session.EndTimeUtc < windowEndUtc ? session.EndTimeUtc : windowEndUtc;
        if (effectiveEnd <= effectiveStart)
        {
            return 0;
        }
        return Math.Max(1, (long)Math.Round((effectiveEnd - effectiveStart).TotalSeconds));
    }

    private static DateTime ParseUtc(string iso)
    {
        return DateTime.Parse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
    }

    private static DetectedApplication MapDetectedApplication(SqliteDataReader reader) => new()
    {
        Id = reader.GetInt64(0),
        ProcessName = reader.GetString(1),
        DisplayName = reader.GetString(2),
        ExecutablePath = reader.GetString(3),
        CategoryId = reader.GetInt64(4),
        CategoryName = reader.GetString(5),
        CategoryColorHex = reader.GetString(6),
        FirstSeenUtc = ParseUtc(reader.GetString(7)),
        LastSeenUtc = ParseUtc(reader.GetString(8)),
        IsExcluded = reader.GetInt32(9) == 1
    };
}
