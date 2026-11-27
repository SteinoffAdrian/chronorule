using System.Globalization;
using System.Text.RegularExpressions;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V4Part5Tests
{
    private sealed class FakeStartupService : IStartupService
    {
        public bool IsStartupEnabled() => false;
        public void SetStartupEnabled(bool enabled) { }
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<(string Title, string Message)> Notifications { get; } = new();
        public void ShowNotification(string title, string message) => Notifications.Add((title, message));
    }

    private static async Task<(
        string TempDir,
        SqliteConnectionFactory Factory,
        AppLogger Logger,
        SettingsService Settings,
        CategoryRepository CategoryRepo,
        ActivityRepository ActivityRepo,
        SecurityGuard Guard,
        FakeNotificationService Notifications,
        FocusAnalyticsService FocusAnalytics,
        UsageReportService ReportService)> CreateHarnessAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4P5_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
        var factory = new SqliteConnectionFactory(Path.Combine(tempDir, "chronorule.db"));
        await new DatabaseInitializer(factory, logger).InitializeAsync();

        var settings = new SettingsService(new FakeStartupService(), logger, tempDir);
        await settings.LoadAsync();
        settings.Current.StorageDirectory = tempDir;

        var categoryRepo = new CategoryRepository(factory);
        var activityRepo = new ActivityRepository(factory);
        var guard = new SecurityGuard();
        var notifications = new FakeNotificationService();

        var focusAnalytics = new FocusAnalyticsService(activityRepo, settings, guard);
        var reportService = new UsageReportService(activityRepo, focusAnalytics, settings, guard, notifications, logger);

        return (tempDir, factory, logger, settings, categoryRepo, activityRepo, guard, notifications, focusAnalytics, reportService);
    }

    private static ActivitySession MakeSession(long appId, DateTime startLocal, int durationSeconds, bool isIdle = false, string? title = null, string? tabId = null)
    {
        var localStart = DateTime.SpecifyKind(startLocal, DateTimeKind.Local);
        var startUtc = localStart.ToUniversalTime();
        var endUtc = startUtc.AddSeconds(durationSeconds);
        return new ActivitySession
        {
            ApplicationId = appId,
            WindowTitle = title ?? "Workspace",
            TabIdentifier = tabId,
            StartTimeUtc = startUtc,
            EndTimeUtc = endUtc,
            DurationSeconds = durationSeconds,
            State = isIdle ? SessionState.Idle : SessionState.Active,
            IsIdle = isIdle
        };
    }

    [Fact]
    public async Task FocusAnalytics_ComputesWeightedScore_DeepBlocks_Interruptions_Recovery_AndGoalStreaks()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var workCat = await h.CategoryRepo.GetByNameAsync("Trabajo") ?? (await h.CategoryRepo.GetAllAsync()).First();
            var funCat = await h.CategoryRepo.GetByNameAsync("Entretenimiento") ?? (await h.CategoryRepo.GetAllAsync()).Last();

            var codeApp = await h.ActivityRepo.UpsertApplicationAsync("code", "VS Code", @"C:\Apps\code.exe", workCat.Id);
            var socialApp = await h.ActivityRepo.UpsertApplicationAsync("youtube", "YouTube", @"C:\Apps\chrome.exe", funCat.Id);

            h.Settings.Current.DeepFocusThresholdMinutes = 25;
            h.Settings.Current.DailyFocusGoalMinutes = 40;

            var today = DateTime.Today;
            var yesterday = today.AddDays(-1);

            // Yesterday: 50 min focused (meets 40m daily goal -> starts streak)
            await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, yesterday.AddHours(10), 50 * 60, title: "Yesterday Work"));

            // Today:
            // 1) 35-min continuous deep focus block (>= 25m threshold)
            await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, today.AddHours(9), 35 * 60, title: "Deep Block"));
            // 2) 3-min distraction (< 0.7 weight, >= 15s after > 2m focus run) -> 1 interruption
            await h.ActivityRepo.InsertSessionAsync(MakeSession(socialApp.Id, today.AddHours(9).AddMinutes(35), 3 * 60, title: "Break Video"));
            // 3) 20-min return to focused work -> recovers the interruption in 180s
            await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, today.AddHours(9).AddMinutes(38), 20 * 60, title: "Recovery Block"));

            var summary = await h.FocusAnalytics.AnalyzeFocusQualityAsync(today, today);

            Assert.InRange(summary.FocusScore, 1, 100);
            Assert.Equal(1, summary.DeepBlocksCount);
            Assert.Equal(35, summary.DeepFocusMinutes);
            Assert.Equal(1, summary.InterruptionsCount);
            Assert.True(summary.ContextSwitchesCount >= 2);
            Assert.Equal(180.0, summary.AverageRecoverySeconds);
            Assert.Equal(180.0, summary.MedianRecoverySeconds);
            Assert.True(summary.DailyGoalReachedToday);
            Assert.True(summary.CurrentGoalStreakDays >= 2);
            Assert.True(summary.BestGoalStreakDays >= summary.CurrentGoalStreakDays);
            Assert.Equal(7, summary.DailyTrend.Count);

            // Changing category weight dynamically adjusts FocusScore
            int highWeightScore = summary.FocusScore;
            h.Settings.Current.CategoryFocusWeights["Trabajo"] = 0.35;
            var reweightedSummary = await h.FocusAnalytics.AnalyzeFocusQualityAsync(today, today);
            Assert.True(reweightedSummary.FocusScore < highWeightScore);
        }
        finally
        {
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task FocusAnalytics_Builds7x24Heatmap_ComparesCustomPeriods_AndGeneratesSafeRuleDrafts()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var workCat = await h.CategoryRepo.GetByNameAsync("Trabajo") ?? (await h.CategoryRepo.GetAllAsync()).First();
            var funCat = await h.CategoryRepo.GetByNameAsync("Entretenimiento") ?? (await h.CategoryRepo.GetAllAsync()).Last();

            var codeApp = await h.ActivityRepo.UpsertApplicationAsync("code", "VS Code", @"C:\Apps\code.exe", workCat.Id);
            var streamApp = await h.ActivityRepo.UpsertApplicationAsync("twitch", "Twitch", @"C:\Apps\chrome.exe", funCat.Id);

            h.Settings.Current.DeepFocusThresholdMinutes = 20;
            var today = DateTime.Today;

            // Period B (earlier days: today-5, today-4): light activity
            await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, today.AddDays(-5).AddHours(10), 25 * 60));

            // Period A (today-2, today-1, today): heavy morning peak focus + repeated 14:00 distractions
            for (int offset = -2; offset <= 0; offset++)
            {
                var day = today.AddDays(offset);
                // 09:00-11:00 deep work
                await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, day.AddHours(9), 60 * 60));
                await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, day.AddHours(10), 45 * 60));

                // 14:00 work followed quickly by distraction (triggers distraction transition + peak interruption hour)
                await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, day.AddHours(14), 5 * 60));
                await h.ActivityRepo.InsertSessionAsync(MakeSession(streamApp.Id, day.AddHours(14).AddMinutes(5), 3 * 60, tabId: "twitch.tv"));
                await h.ActivityRepo.InsertSessionAsync(MakeSession(codeApp.Id, day.AddHours(14).AddMinutes(8), 10 * 60));
            }

            // 1. 7x24 Heatmap check
            var heatmap = await h.FocusAnalytics.BuildWeeklyHeatmapAsync(today, lookbackDays: 14);
            Assert.Equal(7 * 24, heatmap.Cells.Count);
            Assert.True(heatmap.MaxCellMinutes > 0);
            Assert.All(heatmap.Cells, c => Assert.InRange(c.Intensity, 0.0, 1.0));
            var activeHour9 = heatmap.Cells.Where(c => c.Hour == 9 && c.TotalActiveMinutes > 0).ToList();
            Assert.NotEmpty(activeHour9);
            Assert.All(activeHour9, c => Assert.Equal("VS Code", c.TopApplication));

            // 2. Custom Period A vs Period B comparison
            var comp = await h.FocusAnalytics.ComparePeriodsAsync(
                today.AddDays(-2), today,
                today.AddDays(-6), today.AddDays(-4));

            Assert.True(comp.PeriodAActiveSeconds > comp.PeriodBActiveSeconds);
            Assert.True(comp.ActiveDeltaSeconds > 0);
            Assert.True(comp.PeriodADeepMinutes >= 100);
            Assert.NotEmpty(comp.CategoryDeltas);

            // 3. Insights generation + SecurityGuard enforcement + disabled-by-default rule drafts
            var insights = await h.FocusAnalytics.GenerateInsightsAsync(today, lookbackDays: 14);
            Assert.NotEmpty(insights);
            Assert.Contains(insights, i => i.Kind == UsageInsightKind.PeakFocusHours);
            Assert.Contains(insights, i => i.Kind == UsageInsightKind.PostActivityDistraction);

            foreach (var ins in insights)
            {
                Assert.False(string.IsNullOrWhiteSpace(ins.Title));
                Assert.False(string.IsNullOrWhiteSpace(ins.Description));
                if (ins.SuggestedRuleDraft is not null)
                {
                    Assert.False(ins.SuggestedRuleDraft.IsEnabled);
                    var validation = h.Guard.ValidateRule(ins.SuggestedRuleDraft);
                    Assert.True(validation.IsValid, validation.ErrorMessage);
                }
            }
        }
        finally
        {
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task UsageReportService_ExportsReadableAndSafeCsv_AndDeduplicatesScheduledReports()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var workCat = await h.CategoryRepo.GetByNameAsync("Trabajo") ?? (await h.CategoryRepo.GetAllAsync()).First();
            var codeApp = await h.ActivityRepo.UpsertApplicationAsync("code", "VS Code", @"C:\Apps\code.exe", workCat.Id);

            var today = DateTime.Today;
            await h.ActivityRepo.InsertSessionAsync(MakeSession(
                codeApp.Id,
                today.AddHours(9),
                30 * 60,
                title: "=HYPERLINK(\"http://bad.example\",\"Click\")",
                tabId: "+SUM(A1:A2)"));

            // Readable report exports (.md, .html, .txt)
            var mdPath = Path.Combine(h.TempDir, "report.md");
            var htmlPath = Path.Combine(h.TempDir, "report.html");
            var txtPath = Path.Combine(h.TempDir, "report.txt");
            var csvPath = Path.Combine(h.TempDir, "report.csv");

            await h.ReportService.ExportReadableReportAsync(mdPath, today, today, "Daily");
            await h.ReportService.ExportReadableReportAsync(htmlPath, today, today, "Daily");
            await h.ReportService.ExportReadableReportAsync(txtPath, today, today, "Daily");
            await h.ReportService.ExportEnhancedCsvAsync(csvPath, today, today);

            Assert.Contains("# ChronoRule", await File.ReadAllTextAsync(mdPath));
            Assert.Contains("<!DOCTYPE html>", await File.ReadAllTextAsync(htmlPath));
            Assert.Contains("VS Code", await File.ReadAllTextAsync(txtPath));

            var csvContent = await File.ReadAllTextAsync(csvPath);
            Assert.Contains("DailyFocus", csvContent);
            Assert.Contains("Session", csvContent);
            // Formula-injection prefixes must be escaped with leading apostrophe inside CSV quotes
            Assert.Contains("\"'=HYPERLINK", csvContent);
            Assert.Contains("\"'+SUM(A1:A2)\"", csvContent);

            // Scheduled Daily + Weekly reports + .eml outbox + deduplication
            var now = today.AddHours(11);
            h.Settings.Current.AutoDailyReportEnabled = true;
            h.Settings.Current.AutoDailyReportTime = "09:00";
            h.Settings.Current.AutoWeeklyReportEnabled = true;
            h.Settings.Current.AutoWeeklyReportDay = now.DayOfWeek;
            h.Settings.Current.AutoReportShowNotification = true;
            h.Settings.Current.AutoReportSendEmail = true;
            h.Settings.Current.AutoReportRecipientEmail = "report@chronorule.local";
            h.Settings.Current.SmtpHost = string.Empty; // Outbox .eml mode
            await h.Settings.SaveAsync(h.Settings.Current);

            int firstRun = await h.ReportService.CheckAndDispatchScheduledReportsAsync(now);
            Assert.Equal(2, firstRun);
            Assert.Equal(now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), h.Settings.Current.LastAutoDailyReportDate);
            Assert.False(string.IsNullOrWhiteSpace(h.Settings.Current.LastAutoWeeklyReportWeekKey));

            Assert.True(Directory.GetFiles(Path.Combine(h.TempDir, "Reports"), "*.md").Length >= 2);
            Assert.True(Directory.GetFiles(Path.Combine(h.TempDir, "Outbox"), "*.eml").Length >= 2);
            Assert.Equal(2, h.Notifications.Notifications.Count);

            // Second check in the same day/week must not duplicate
            int secondRun = await h.ReportService.CheckAndDispatchScheduledReportsAsync(now.AddHours(2));
            Assert.Equal(0, secondRun);
        }
        finally
        {
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task SettingsService_NormalizesPart5Settings_AndRestoresCanonicalDashboardCards()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4P5Set_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var svc = new SettingsService(new FakeStartupService(), logger, tempDir);
            await svc.LoadAsync();

            var dirty = svc.Current.Clone();
            dirty.DeepFocusThresholdMinutes = 2; // Out of range [10..240]
            dirty.AutoDailyReportTime = "not-a-time";
            dirty.CategoryFocusWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
            {
                ["Trabajo"] = 99.0,
                ["Gaming"] = -3.0
            };
            dirty.DashboardCards = new List<DashboardCardConfig>
            {
                new() { CardId = DashboardCardIds.Insights, IsVisible = false, Order = 5 },
                new() { CardId = DashboardCardIds.Insights, IsVisible = true, Order = 6 }, // Duplicate
                new() { CardId = "invalid_card_id", IsVisible = true, Order = 0 }         // Invalid
            };
            dirty.CommandPaletteHotkeyEnabled = true;
            dirty.CommandPaletteHotkeyModifiers = "Ctrl+Alt";
            dirty.CommandPaletteHotkeyKey = "K";

            await svc.SaveAsync(dirty);

            var reloadedSvc = new SettingsService(new FakeStartupService(), logger, tempDir);
            var loaded = await reloadedSvc.LoadAsync();

            Assert.Equal(10, loaded.DeepFocusThresholdMinutes);
            Assert.Equal("20:00", loaded.AutoDailyReportTime);
            Assert.Equal(2.0, loaded.CategoryFocusWeights["Trabajo"]);
            Assert.Equal(0.0, loaded.CategoryFocusWeights["Gaming"]);
            Assert.True(loaded.CategoryFocusWeights.ContainsKey("Estudio"));

            Assert.Equal(DashboardCardIds.DefaultOrder.Count, loaded.DashboardCards.Count);
            Assert.DoesNotContain(loaded.DashboardCards, c => c.CardId == "invalid_card_id");
            Assert.Equal(
                DashboardCardIds.DefaultOrder.Count,
                loaded.DashboardCards.Select(c => c.CardId).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.False(loaded.DashboardCards.First(c => c.CardId == DashboardCardIds.Insights).IsVisible);

            Assert.True(loaded.CommandPaletteHotkeyEnabled);
            Assert.Equal("K", loaded.CommandPaletteHotkeyKey);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void CommandPaletteFilter_MatchesMultiTokenQueriesCaseInsensitively()
    {
        var items = new List<CommandPaletteItem>
        {
            new()
            {
                Id = "nav:stats",
                Title = "Estadísticas",
                Subtitle = "Abrir sección Estadísticas",
                CategoryLabel = "Navegación",
                Category = CommandPaletteCategory.Navigation,
                SearchKeywords = "nav stats heatmap"
            },
            new()
            {
                Id = "prof:work",
                Title = "Activar perfil: Trabajo / Deep Work",
                Subtitle = "LeftHalf",
                CategoryLabel = "Perfil",
                Category = CommandPaletteCategory.Profile,
                SearchKeywords = "profile mode modo trabajo code"
            },
            new()
            {
                Id = "sys:panic",
                Title = "Activar / salir del modo pánico",
                Subtitle = "Ctrl+Alt+Shift+P",
                CategoryLabel = "Sistema",
                Category = CommandPaletteCategory.System,
                SearchKeywords = "panic emergencia pause"
            }
        };

        Assert.Equal(3, CommandPaletteFilter.Filter(items, "").Count);
        Assert.Equal("prof:work", Assert.Single(CommandPaletteFilter.Filter(items, "prof TRAB")).Id);
        Assert.Equal("nav:stats", Assert.Single(CommandPaletteFilter.Filter(items, "HEATMAP")).Id);
        Assert.Empty(CommandPaletteFilter.Filter(items, "nonexistent token"));
    }

    [Fact]
    public void LocalizationDictionaries_IncludeAllPart5KeysAcross4Languages()
    {
        string[] requiredPart5Keys =
        {
            "Dash_CommandPaletteBtn", "Dash_CardFocusToday", "Dash_CardActiveMode",
            "Dash_CardUpcomingRules", "Dash_CardRecentErrors", "Dash_CardAppHealth", "Dash_CardInsights",
            "CmdPal_Title", "CmdPal_SearchPlaceholder", "CmdPal_ProfileActivateFormat",
            "Stat_FocusScoreLabel", "Stat_HeatmapTooltipFormat", "Stat_CompareSummaryFormat",
            "Stat_StreakSummaryFormat", "Insight_PeakFocusTitle", "Rep_TitleRangeFormat",
            "Set_CardAutoReportsTitle", "Set_HotkeysAllOk", "Set_HotkeysWarnFormat"
        };

        var dicts = LocalizationManager.AllDictionaries;
        Assert.Equal(4, dicts.Count);

        foreach (var lang in dicts.Keys)
        {
            foreach (var key in requiredPart5Keys)
            {
                Assert.True(dicts[lang].TryGetValue(key, out var val), $"Missing '{key}' in {lang}");
                Assert.False(string.IsNullOrWhiteSpace(val), $"Empty '{key}' in {lang}");
            }
        }

        var baseDict = dicts[AppLanguage.SpanishArgentina];
        foreach (var lang in new[] { AppLanguage.SpanishNeutral, AppLanguage.English, AppLanguage.Portuguese })
        {
            var other = dicts[lang];
            Assert.Equal(baseDict.Count, other.Count);
            foreach (var kv in baseDict)
            {
                Assert.True(other.TryGetValue(kv.Key, out var translated), $"Missing '{kv.Key}' in {lang}");
                var basePh = Regex.Matches(kv.Value, @"\{\d+[^}]*\}").Select(m => m.Value).OrderBy(x => x).ToList();
                var otherPh = Regex.Matches(translated!, @"\{\d+[^}]*\}").Select(m => m.Value).OrderBy(x => x).ToList();
                Assert.Equal(basePh, otherPh);
            }
        }
    }
}
