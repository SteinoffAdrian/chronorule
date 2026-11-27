using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V2FeaturesTests
{
    private sealed class FakeStartupService : IStartupService
    {
        public bool Enabled { get; set; }
        public bool IsStartupEnabled() => Enabled;
        public void SetStartupEnabled(bool enabled) => Enabled = enabled;
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<(string Title, string Message)> Notifications { get; } = new();
        public void ShowNotification(string title, string message) => Notifications.Add((title, message));
    }

    private sealed class FakeMonitorService : IActivityMonitorService
    {
        public bool IsRunning => true;
        public bool IsUserIdle => false;
        public bool IsGuestMode { get; private set; }
        public bool IsEventHookActive => false;
        public bool IsOnBattery => false;
        public double LastTickLatencyMs => 1.0;
        public double AverageTickLatencyMs => 1.0;
        public ForegroundWindowInfo? CurrentForegroundWindow => null;
        public ActivitySession? CurrentActiveSession => null;
        public TimeSpan CurrentContinuousActivity { get; private set; }

        public event EventHandler<bool>? MonitoringStateChanged;
        public event EventHandler<bool>? GuestModeChanged;
        public event EventHandler<ActivityStateChangedEventArgs>? ActivityUpdated;
        public event EventHandler<ForegroundWindowInfo>? ForegroundApplicationChanged;
        public event EventHandler<ForegroundWindowInfo>? WindowTitleChanged;
        public event EventHandler<ProcessLifecycleEventArgs>? ProcessLifecycleChanged;
        public event EventHandler<IdleTransitionEventArgs>? IdleStateChanged;
        public event EventHandler<TimeSpan>? ContinuousActivityTick;

        public void RaiseContinuousTick(TimeSpan duration)
        {
            CurrentContinuousActivity = duration;
            ContinuousActivityTick?.Invoke(this, duration);
        }

        public void RaiseIdleTransition(bool isNowIdle)
        {
            IdleStateChanged?.Invoke(this, new IdleTransitionEventArgs
            {
                IsNowIdle = isNowIdle,
                PreviousIdleDuration = TimeSpan.FromMinutes(10)
            });
        }

        public Task StartAsync(CancellationToken ct = default)
        {
            MonitoringStateChanged?.Invoke(this, true);
            ActivityUpdated?.Invoke(this, new ActivityStateChangedEventArgs());
            ForegroundApplicationChanged?.Invoke(this, new ForegroundWindowInfo());
            WindowTitleChanged?.Invoke(this, new ForegroundWindowInfo());
            ProcessLifecycleChanged?.Invoke(this, new ProcessLifecycleEventArgs());
            return Task.CompletedTask;
        }

        public Task StopAsync() => Task.CompletedTask;

        public Task SetGuestModeAsync(bool enabled, CancellationToken ct = default)
        {
            IsGuestMode = enabled;
            GuestModeChanged?.Invoke(this, enabled);
            return Task.CompletedTask;
        }

        public void Dispose() { }
    }

    [Fact]
    public void LocalizationManager_AllLanguagesHaveExactKeyParity()
    {
        var all = LocalizationManager.AllDictionaries;
        var baseKeys = all[AppLanguage.SpanishArgentina].Keys.ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(baseKeys);

        foreach (var lang in Enum.GetValues<AppLanguage>())
        {
            Assert.True(all.ContainsKey(lang), $"Falta el diccionario para {lang}.");
            var dict = all[lang];
            var keys = dict.Keys.ToHashSet(StringComparer.Ordinal);

            var missing = baseKeys.Except(keys).ToList();
            var extra = keys.Except(baseKeys).ToList();

            Assert.Empty(missing);
            Assert.Empty(extra);
            Assert.All(dict.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
        }
    }

    [Fact]
    public void LocalizationManager_ProvidesLabelsForAllEnumsInAllLanguages()
    {
        var prev = LocalizationManager.CurrentLanguage;
        try
        {
            foreach (var lang in Enum.GetValues<AppLanguage>())
            {
                LocalizationManager.SetLanguage(lang);

                AssertAllEnumValuesLocalized<AppLanguage>();
                AssertAllEnumValuesLocalized<ThemeMode>();
                AssertAllEnumValuesLocalized<StyleProfile>();
                AssertAllEnumValuesLocalized<TriggerType>();
                AssertAllEnumValuesLocalized<ScheduleRecurrence>();
                AssertAllEnumValuesLocalized<ConditionType>();
                AssertAllEnumValuesLocalized<ActionType>();
                AssertAllEnumValuesLocalized<ExecutionStatus>();
                AssertAllEnumValuesLocalized<SessionState>();
            }
        }
        finally
        {
            LocalizationManager.SetLanguage(prev);
        }
    }

    private static void AssertAllEnumValuesLocalized<TEnum>() where TEnum : struct, Enum
    {
        foreach (var value in Enum.GetValues<TEnum>())
        {
            var expectedPrefix = $"Enum_{typeof(TEnum).Name}_";
            var label = LocalizationManager.GetEnumLabel(value);
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.DoesNotContain(expectedPrefix, label, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LocalizationManager_SwitchesLanguageAndRaisesEvent()
    {
        var prev = LocalizationManager.CurrentLanguage;
        try
        {
            LocalizationManager.SetLanguage(AppLanguage.SpanishArgentina);
            AppLanguage? observed = null;
            void Handler(object? _, AppLanguage lang) => observed = lang;
            LocalizationManager.LanguageChanged += Handler;

            try
            {
                LocalizationManager.SetLanguage(AppLanguage.English);
                Assert.Equal(AppLanguage.English, observed);
                Assert.Equal("Settings", LocalizationManager.Get("Nav_Settings"));

                LocalizationManager.SetLanguage(AppLanguage.SpanishArgentina);
                Assert.Equal("Configuración", LocalizationManager.Get("Nav_Settings"));
                Assert.Contains("vos", LocalizationManager.Get("Dash_Subtitle"), StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                LocalizationManager.LanguageChanged -= Handler;
            }
        }
        finally
        {
            LocalizationManager.SetLanguage(prev);
        }
    }

    [Fact]
    public void RuleTemplateFactory_CreatesValidRulesForAllTemplates()
    {
        var guard = new SecurityGuard();
        foreach (var kind in Enum.GetValues<RuleTemplateKind>())
        {
            var rule = RuleTemplateFactory.Create(kind);
            var validation = guard.ValidateRule(rule);

            Assert.True(validation.IsValid, $"Template {kind} inválido: {validation.ErrorMessage}");
            Assert.True(rule.IsEnabled);
            Assert.NotEmpty(rule.Actions);
        }
    }

    [Fact]
    public async Task SettingsService_NormalizesV2BoundsAndResetsToDefaults()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV2Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var prevLang = LocalizationManager.CurrentLanguage;

        try
        {
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var service = new SettingsService(new FakeStartupService(), logger, tempDir);
            await service.LoadAsync();

            var custom = new AppSettings
            {
                Language = AppLanguage.English,
                ThemeMode = ThemeMode.Dark,
                StyleProfile = StyleProfile.EditorialSober,
                CompactSidebar = true,
                DailyFocusGoalMinutes = 5,     // Below min (15)
                BreakReminderMinutes = 9999,   // Above max (240)
                EnableBreakReminder = true,
                ConfirmBeforeExit = true,
                CaptureWindowTitles = true,
                AllowCustomCommands = true
            };

            await service.SaveAsync(custom);
            Assert.Equal(15, service.Current.DailyFocusGoalMinutes);
            Assert.Equal(240, service.Current.BreakReminderMinutes);
            Assert.Equal(ThemeMode.Dark, service.Current.ThemeMode);
            Assert.Equal(StyleProfile.EditorialSober, service.Current.StyleProfile);

            var reset = await service.ResetToDefaultsAsync();
            Assert.Equal(AppLanguage.SpanishArgentina, reset.Language);
            Assert.Equal(ThemeMode.Dark, reset.ThemeMode);
            Assert.Equal(StyleProfile.ModernVibrant, reset.StyleProfile);
            Assert.Equal(240, reset.DailyFocusGoalMinutes);
            Assert.Equal(50, reset.BreakReminderMinutes);
            Assert.False(reset.CaptureWindowTitles);
            Assert.False(reset.AllowCustomCommands);
            Assert.False(reset.CompactSidebar);
        }
        finally
        {
            LocalizationManager.SetLanguage(prevLang);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task BreakReminderService_TriggersAtIntervalAndResetsAfterIdle()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleBreakTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var prevLang = LocalizationManager.CurrentLanguage;

        try
        {
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var settings = new SettingsService(new FakeStartupService(), logger, tempDir);
            await settings.LoadAsync();
            settings.Current.EnableBreakReminder = true;
            settings.Current.EnableNotifications = true;
            settings.Current.BreakReminderMinutes = 25;

            var monitor = new FakeMonitorService();
            var notifications = new FakeNotificationService();

            using var reminderService = new BreakReminderService(monitor, settings, notifications);

            monitor.RaiseContinuousTick(TimeSpan.FromMinutes(10));
            Assert.Empty(notifications.Notifications);

            monitor.RaiseContinuousTick(TimeSpan.FromMinutes(25));
            Assert.Single(notifications.Notifications);

            monitor.RaiseContinuousTick(TimeSpan.FromMinutes(35));
            Assert.Single(notifications.Notifications);

            monitor.RaiseContinuousTick(TimeSpan.FromMinutes(50));
            Assert.Equal(2, notifications.Notifications.Count);

            // Returning from idle resets the interval counter
            monitor.RaiseIdleTransition(isNowIdle: false);
            monitor.RaiseContinuousTick(TimeSpan.FromMinutes(25));
            Assert.Equal(3, notifications.Notifications.Count);
        }
        finally
        {
            LocalizationManager.SetLanguage(prevLang);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
