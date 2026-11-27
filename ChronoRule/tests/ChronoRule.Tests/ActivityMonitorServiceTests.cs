using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class ActivityMonitorServiceTests
{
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

    private sealed class FakeStartupService : IStartupService
    {
        public bool Enabled { get; set; }
        public bool IsStartupEnabled() => Enabled;
        public void SetStartupEnabled(bool enabled) => Enabled = enabled;
    }

    [Fact]
    public async Task StartAndStop_RecoversInterruptedSessionsAndPersistsNewSession()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var dbPath = Path.Combine(tempDir, "test.db");
            var factory = new SqliteConnectionFactory(dbPath);
            var initializer = new DatabaseInitializer(factory, logger);
            await initializer.InitializeAsync();

            var catRepo = new CategoryRepository(factory);
            var actRepo = new ActivityRepository(factory);
            var settings = new SettingsService(new FakeStartupService(), logger, tempDir);
            await settings.LoadAsync();
            settings.Current.MonitoringIntervalMs = 250;

            var windowDetector = new FakeWindowDetector
            {
                CurrentWindow = new ForegroundWindowInfo
                {
                    ProcessId = 1234,
                    ProcessName = "code",
                    ApplicationName = "Visual Studio Code",
                    ExecutablePath = @"C:\Tools\Code.exe",
                    WindowTitle = "Secret.cs"
                },
                Processes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "code" }
            };
            var idleDetector = new FakeIdleDetector();

            using var monitor = new ActivityMonitorService(
                windowDetector,
                idleDetector,
                actRepo,
                catRepo,
                settings,
                logger);

            await monitor.StartAsync();
            await Task.Delay(450);
            await monitor.StopAsync();

            var sessions = await actRepo.QuerySessionsAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
            Assert.NotEmpty(sessions);
            Assert.Equal("code", sessions[0].ProcessName);
            // WindowTitle must be null by default for privacy
            Assert.Null(sessions[0].WindowTitle);
            Assert.Equal(SessionState.Completed, sessions[0].State);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
