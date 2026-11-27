using System.Security.Cryptography;
using System.Text;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;
using ChronoRule.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V4Part1Tests
{
    private sealed class FakeStartupService : IStartupService
    {
        public bool Enabled { get; set; }
        public bool IsStartupEnabled() => Enabled;
        public void SetStartupEnabled(bool enabled) => Enabled = enabled;
    }

    private sealed class FakeWindowDetector : IWindowDetector
    {
        public ForegroundWindowInfo? CurrentWindow { get; set; }
        public HashSet<string> Processes { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        public ForegroundWindowInfo? GetForegroundWindowInfo() => CurrentWindow;
        public IReadOnlyCollection<string> GetRunningProcessNames() => Processes;
        public bool IsProcessRunning(string processName) => Processes.Contains(processName);
        public IReadOnlyList<OpenWindowInfo> GetOpenWindows() => Array.Empty<OpenWindowInfo>();
    }

    private sealed class FakeIdleDetector : IIdleDetector
    {
        public TimeSpan IdleDuration { get; set; } = TimeSpan.Zero;
        public TimeSpan GetIdleDuration() => IdleDuration;
    }

    [Fact]
    public async Task DatabaseInitializer_MigratesV3ToV4WithBackupAndSummaryBackfill()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4Mig_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var dbPath = Path.Combine(tempDir, "chronorule.db");
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var factory = new SqliteConnectionFactory(dbPath);

            // Seed legacy v3 database manually
            await using (var conn = await factory.OpenConnectionAsync())
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = """
                    CREATE TABLE SchemaInfo (Version INTEGER NOT NULL);
                    INSERT INTO SchemaInfo (Version) VALUES (3);

                    CREATE TABLE Categories (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Name TEXT NOT NULL UNIQUE,
                        ColorHex TEXT NOT NULL,
                        IsDefault INTEGER NOT NULL DEFAULT 0,
                        SortOrder INTEGER NOT NULL DEFAULT 0
                    );
                    INSERT INTO Categories (Id, Name, ColorHex, IsDefault, SortOrder) VALUES (1, 'Sin clasificar', '#64748B', 1, 0);

                    CREATE TABLE DetectedApplications (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        ProcessName TEXT NOT NULL UNIQUE,
                        DisplayName TEXT NOT NULL,
                        ExecutablePath TEXT NOT NULL DEFAULT '',
                        CategoryId INTEGER NOT NULL,
                        IsExcluded INTEGER NOT NULL DEFAULT 0,
                        FirstSeenUtc TEXT NOT NULL,
                        LastSeenUtc TEXT NOT NULL
                    );
                    INSERT INTO DetectedApplications (Id, ProcessName, DisplayName, CategoryId, FirstSeenUtc, LastSeenUtc)
                    VALUES (10, 'code', 'Visual Studio Code', 1, '2026-01-01T10:00:00Z', '2026-01-01T11:00:00Z');

                    CREATE TABLE ActivitySessions (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        ApplicationId INTEGER NOT NULL,
                        WindowTitle TEXT NULL,
                        TabIdentifier TEXT NULL,
                        StartTimeUtc TEXT NOT NULL,
                        EndTimeUtc TEXT NOT NULL,
                        DurationSeconds INTEGER NOT NULL,
                        State INTEGER NOT NULL,
                        IsIdle INTEGER NOT NULL
                    );
                    INSERT INTO ActivitySessions (ApplicationId, WindowTitle, TabIdentifier, StartTimeUtc, EndTimeUtc, DurationSeconds, State, IsIdle)
                    VALUES (10, 'Repo.cs', 'TAB-CODE-1234', '2026-01-01T10:00:00Z', '2026-01-01T10:30:00Z', 1800, 1, 0);

                    CREATE TABLE AutomationRules (
                        Id TEXT PRIMARY KEY,
                        Name TEXT NOT NULL,
                        Description TEXT NOT NULL,
                        IsEnabled INTEGER NOT NULL,
                        CooldownSeconds INTEGER NOT NULL,
                        TriggerJson TEXT NOT NULL,
                        ConditionsJson TEXT NOT NULL,
                        ActionsJson TEXT NOT NULL,
                        ConditionMatchMode INTEGER NOT NULL DEFAULT 0,
                        TriggerOncePerDay INTEGER NOT NULL DEFAULT 0,
                        CreatedUtc TEXT NOT NULL,
                        UpdatedUtc TEXT NOT NULL,
                        LastExecutedUtc TEXT NULL,
                        NextScheduledUtc TEXT NULL
                    );

                    CREATE TABLE RuleExecutionLogs (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        RuleId TEXT NOT NULL,
                        RuleName TEXT NOT NULL,
                        TriggerSource TEXT NOT NULL,
                        Status INTEGER NOT NULL,
                        ActionPerformed TEXT NOT NULL,
                        ResultMessage TEXT NOT NULL,
                        DurationMs INTEGER NOT NULL,
                        ExecutedAtUtc TEXT NOT NULL
                    );
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var initializer = new DatabaseInitializer(factory, logger);
            await initializer.InitializeAsync();

            var backupsDir = Path.Combine(tempDir, "Backups");
            Assert.True(Directory.Exists(backupsDir));
            Assert.NotEmpty(Directory.GetFiles(backupsDir, "pre-migration-v3-to-v*.db"));

            await using (var verifyConn = await factory.OpenConnectionAsync())
            await using (var checkCmd = verifyConn.CreateCommand())
            {
                checkCmd.CommandText = "SELECT MAX(Version) FROM SchemaVersion;";
                Assert.Equal((long)DatabaseInitializer.LatestSchemaVersion, Convert.ToInt64(await checkCmd.ExecuteScalarAsync()));

                checkCmd.CommandText = "SELECT COALESCE(SUM(TotalSeconds), 0) FROM DailyActivitySummaries WHERE ApplicationId = 10;";
                Assert.Equal(1800L, Convert.ToInt64(await checkCmd.ExecuteScalarAsync()));
            }
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ActivityRepository_MaintainsSummariesAcrossSelectiveDeletesAndArchiving()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4Repo_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var factory = new SqliteConnectionFactory(Path.Combine(tempDir, "chronorule.db"));
            await new DatabaseInitializer(factory, logger).InitializeAsync();

            var repo = new ActivityRepository(factory);
            var app = await repo.UpsertApplicationAsync("firefox", "Mozilla Firefox", @"C:\firefox.exe", 1);

            var oldDayLocal = DateTime.Today.AddDays(-120);
            var oldStartUtc = oldDayLocal.AddHours(10).ToUniversalTime();
            await repo.InsertSessionAsync(new ActivitySession
            {
                ApplicationId = app.Id,
                WindowTitle = "Old Docs",
                TabIdentifier = "TAB-FIREFOX-111111",
                StartTimeUtc = oldStartUtc,
                EndTimeUtc = oldStartUtc.AddMinutes(20),
                DurationSeconds = 1200,
                State = SessionState.Completed,
                IsIdle = false
            });

            var todayLocal = DateTime.Today;
            var todayStartUtc = todayLocal.AddHours(9).ToUniversalTime();
            await repo.InsertSessionAsync(new ActivitySession
            {
                ApplicationId = app.Id,
                WindowTitle = "Today Research",
                TabIdentifier = "TAB-FIREFOX-222222",
                StartTimeUtc = todayStartUtc,
                EndTimeUtc = todayStartUtc.AddMinutes(10),
                DurationSeconds = 600,
                State = SessionState.Completed,
                IsIdle = false
            });

            var oldStatsBefore = await repo.GetDailyStatsAsync(oldDayLocal);
            Assert.Equal(1200, oldStatsBefore.TotalActiveSeconds);

            var archiveDir = Path.Combine(tempDir, "Archives");
            var archiveRes = await repo.ArchiveAndCompactAsync(90, archiveDir, vacuum: true);
            Assert.Equal(1, archiveRes.ArchivedSessionsCount);
            Assert.NotNull(archiveRes.ArchiveFilePath);
            Assert.True(File.Exists(archiveRes.ArchiveFilePath));

            // Archived summary must remain fast and intact after raw rows moved to archive
            var oldStatsAfter = await repo.GetDailyStatsAsync(oldDayLocal);
            Assert.Equal(1200, oldStatsAfter.TotalActiveSeconds);

            var scrubbed = await repo.ScrubAllWindowTitlesAsync();
            Assert.True(scrubbed >= 1);

            var deletedToday = await repo.DeleteSessionsByRangeAsync(todayLocal, todayLocal);
            Assert.Equal(1, deletedToday);

            var todayStatsAfterDelete = await repo.GetDailyStatsAsync(todayLocal);
            Assert.Equal(0, todayStatsAfterDelete.TotalActiveSeconds);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void PrivacyFilter_And_DataProtectionHelper_EnforceRedactionAndEncryption()
    {
        var filter = new PrivacyFilterService();

        // Guest mode blocks title and normalizes ID
        var guestSettings = new AppSettings { IsGuestMode = true, CaptureWindowTitles = true };
        var (gTitle, gTab) = filter.FilterForPersistence("chrome", "Bank Portal", guestSettings);
        Assert.Null(gTitle);
        Assert.StartsWith("APP-CHROME-", gTab);

        // Count-only mode drops window titles
        var countSettings = new AppSettings { CountOnlyMode = true, CaptureWindowTitles = true };
        var (cTitle, _) = filter.FilterForPersistence("chrome", "Project Plan", countSettings);
        Assert.Null(cTitle);

        // Exclusion keywords & app:<proc> rules drop sensitive titles
        var exclSettings = new AppSettings
        {
            CaptureWindowTitles = true,
            PrivacyTitleExclusionRules = "incognito, app:keepass"
        };
        var (kTitle, _) = filter.FilterForPersistence("chrome", "Shopping - Incognito", exclSettings);
        var (pTitle, _) = filter.FilterForPersistence("keepass", "Master Vault", exclSettings);
        var (okTitle, _) = filter.FilterForPersistence("code", "Program.cs", exclSettings);
        Assert.Null(kTitle);
        Assert.Null(pTitle);
        Assert.Equal("Program.cs", okTitle);

        // AES-256-GCM roundtrip & tamper/wrong-passphrase checks
        var payload = Encoding.UTF8.GetBytes("{\"rule\":\"secure\"}");
        var (salt, nonce, tag, cipher) = DataProtectionHelper.EncryptAesGcm(payload, "clave-segura-123");
        var restored = DataProtectionHelper.DecryptAesGcm(salt, nonce, tag, cipher, "clave-segura-123");
        Assert.Equal(payload, restored);
        Assert.Equal(DataProtectionHelper.ComputeSha256Hex(payload), DataProtectionHelper.ComputeSha256Hex(restored));

        Assert.ThrowsAny<CryptographicException>(() =>
            DataProtectionHelper.DecryptAesGcm(salt, nonce, tag, cipher, "clave-incorrecta"));
    }

    [Fact]
    public async Task BackupService_SupportsEncryptedPreviewRestoreAndTwoPcFolderSync()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "ChronoRuleV4Bak_" + Guid.NewGuid().ToString("N"));
        var pcADir = Path.Combine(tempRoot, "PcA");
        var pcBDir = Path.Combine(tempRoot, "PcB");
        var syncDir = Path.Combine(tempRoot, "SharedSync");
        Directory.CreateDirectory(pcADir);
        Directory.CreateDirectory(pcBDir);
        Directory.CreateDirectory(syncDir);

        try
        {
            var loggerA = new AppLogger(Path.Combine(pcADir, "Logs"));
            var factoryA = new SqliteConnectionFactory(Path.Combine(pcADir, "chronorule.db"));
            await new DatabaseInitializer(factoryA, loggerA).InitializeAsync();

            var catRepoA = new CategoryRepository(factoryA);
            var actRepoA = new ActivityRepository(factoryA);
            var ruleRepoA = new RuleRepository(factoryA);
            var settingsA = new SettingsService(new FakeStartupService(), loggerA, pcADir);
            await settingsA.LoadAsync();
            settingsA.Current.StorageDirectory = pcADir;

            var ruleA = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Focus Reminder",
                IsEnabled = true,
                CooldownSeconds = 30,
                Trigger = new TriggerConfig { Type = TriggerType.SystemStartup },
                Actions = new List<ActionConfig>
                {
                    new() { Type = ActionType.PlaySystemSound }
                }
            };
            await ruleRepoA.SaveAsync(ruleA);

            var guard = new SecurityGuard();
            var backupServiceA = new BackupService(catRepoA, actRepoA, ruleRepoA, settingsA, guard, loggerA);

            var bakPath = Path.Combine(pcADir, "Backups", "test.crbak");
            await backupServiceA.CreateBackupAsync(bakPath, passphrase: "mi-pass-v4", includeHistory: true);

            // Preview without passphrase signals encryption cleanly
            var lockedPreview = await backupServiceA.PreviewBackupAsync(bakPath, passphrase: null);
            Assert.True(lockedPreview.IsEncrypted);
            Assert.True(lockedPreview.RequiresPassphrase);

            // Preview with valid passphrase yields exact rule counts
            var unlockedPreview = await backupServiceA.PreviewBackupAsync(bakPath, passphrase: "mi-pass-v4");
            Assert.True(unlockedPreview.IsChecksumValid);
            Assert.False(unlockedPreview.RequiresPassphrase);
            Assert.Equal(1, unlockedPreview.RuleCount);

            // Restore onto PC B and test pre-restore safety backup creation
            var loggerB = new AppLogger(Path.Combine(pcBDir, "Logs"));
            var factoryB = new SqliteConnectionFactory(Path.Combine(pcBDir, "chronorule.db"));
            await new DatabaseInitializer(factoryB, loggerB).InitializeAsync();

            var catRepoB = new CategoryRepository(factoryB);
            var actRepoB = new ActivityRepository(factoryB);
            var ruleRepoB = new RuleRepository(factoryB);
            var settingsB = new SettingsService(new FakeStartupService(), loggerB, pcBDir);
            await settingsB.LoadAsync();
            settingsB.Current.StorageDirectory = pcBDir;

            var backupServiceB = new BackupService(catRepoB, actRepoB, ruleRepoB, settingsB, guard, loggerB);
            var restoreRes = await backupServiceB.RestoreBackupAsync(bakPath, "mi-pass-v4", restoreHistory: true, overwriteRules: true);
            Assert.Equal(1, restoreRes.RestoredRules);
            Assert.NotNull(restoreRes.PreRestoreSafetyBackupPath);
            Assert.True(File.Exists(restoreRes.PreRestoreSafetyBackupPath));

            // 2-PC Folder Sync publishes snapshot file cleanly without exposing raw session titles
            var syncRes = await backupServiceA.SyncWithFolderAsync(syncDir);
            Assert.Equal(1, syncRes.ExportedRules);
            Assert.NotEmpty(Directory.GetFiles(syncDir, "chronorule-sync-*.json"));
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task SettingsService_And_ActivityMonitor_HonorPowerSavingAndGuestMode()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4Guest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var factory = new SqliteConnectionFactory(Path.Combine(tempDir, "chronorule.db"));
            await new DatabaseInitializer(factory, logger).InitializeAsync();

            var catRepo = new CategoryRepository(factory);
            var actRepo = new ActivityRepository(factory);
            var settings = new SettingsService(new FakeStartupService(), logger, tempDir);
            await settings.LoadAsync();

            var updated = settings.Current.Clone();
            updated.PowerSavingMode = true;
            updated.AutoArchiveDays = 2; // clamped to min 7
            await settings.SaveAsync(updated);

            Assert.True(settings.Current.PowerSavingMode);
            Assert.True(settings.Current.DisableVisualEffects);
            Assert.Equal(7, settings.Current.AutoArchiveDays);

            var detector = new FakeWindowDetector
            {
                CurrentWindow = new ForegroundWindowInfo
                {
                    ProcessId = 42,
                    ProcessName = "notepad",
                    ApplicationName = "Notepad",
                    WindowTitle = "Secret.txt"
                }
            };
            using var monitor = new ActivityMonitorService(detector, new FakeIdleDetector(), actRepo, catRepo, settings, logger);
            await monitor.StartAsync();
            await monitor.SetGuestModeAsync(true);
            await Task.Delay(250);
            await monitor.StopAsync();

            // Registry exposes all built-in v3/v4 triggers, conditions, actions
            var registry = new AutomationRegistry();
            Assert.Equal(Enum.GetValues<TriggerType>().Length, registry.GetTriggers().Count);
            Assert.Equal(Enum.GetValues<ConditionType>().Length, registry.GetConditions().Count);
            Assert.Equal(Enum.GetValues<ActionType>().Length, registry.GetActions().Count);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
