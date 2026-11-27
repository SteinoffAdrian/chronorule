using ChronoRule.Core.Automation;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V4Part3Tests
{
    private sealed class FakeStartupService : IStartupService
    {
        public bool IsStartupEnabled() => false;
        public void SetStartupEnabled(bool enabled) { }
    }

    private sealed class FakeWindowDetector : IWindowDetector, IPowerStatusProvider
    {
        public ForegroundWindowInfo? CurrentWindow { get; set; }
        public HashSet<string> Running { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<OpenWindowInfo> Windows { get; set; } = new();
        public SystemPowerState PowerState { get; set; } = new(false, 100);

        public ForegroundWindowInfo? GetForegroundWindowInfo() => CurrentWindow;
        public IReadOnlyCollection<string> GetRunningProcessNames() => Running;
        public bool IsProcessRunning(string processName) => Running.Contains(processName);
        public IReadOnlyList<OpenWindowInfo> GetOpenWindows() => Windows;
        public SystemPowerState GetPowerState() => PowerState;
    }

    private sealed class FakeWindowControlService : IWindowControlService
    {
        public bool FocusWindow(nint windowHandle) => true;
        public bool MinimizeWindow(nint windowHandle) => true;
        public bool MaximizeWindow(nint windowHandle) => true;
        public bool RestoreWindow(nint windowHandle) => true;
        public bool IsWindowMinimized(nint windowHandle) => false;
        public bool CloseWindow(nint windowHandle) => true;
    }

    private sealed class FakeClipboardService : IClipboardService
    {
        public string CurrentText { get; set; } = "initial-clipboard";
        public void SetText(string text) => CurrentText = text;
        public bool TrySetText(string text) { CurrentText = text; return true; }
        public string? TryGetText() => CurrentText;
    }

    private sealed class FakeIdleDetector : IIdleDetector
    {
        public TimeSpan GetIdleDuration() => TimeSpan.Zero;
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<(string Title, string Message)> Notifications { get; } = new();
        public void ShowNotification(string title, string message) => Notifications.Add((title, message));
    }

    private sealed class FakeConfirmationService : IConfirmationService
    {
        public bool Result { get; set; } = true;
        public int CallCount { get; private set; }
        public Task<bool> ConfirmAsync(string title, string message, ConfirmationRiskLevel riskLevel)
        {
            CallCount++;
            return Task.FromResult(Result);
        }
    }

    private sealed class FakeMonitorService : IActivityMonitorService
    {
        public bool IsRunning => true;
        public bool IsUserIdle => false;
        public bool IsGuestMode => false;
        public bool IsEventHookActive => true;
        public bool IsOnBattery => false;
        public double LastTickLatencyMs => 0.4;
        public double AverageTickLatencyMs => 0.4;
        public ForegroundWindowInfo? CurrentForegroundWindow { get; set; }
        public ActivitySession? CurrentActiveSession => null;
        public TimeSpan CurrentContinuousActivity => TimeSpan.FromMinutes(15);

        public event EventHandler<bool>? MonitoringStateChanged { add { } remove { } }
        public event EventHandler<bool>? GuestModeChanged { add { } remove { } }
        public event EventHandler<ActivityStateChangedEventArgs>? ActivityUpdated { add { } remove { } }
        public event EventHandler<ForegroundWindowInfo>? ForegroundApplicationChanged { add { } remove { } }
        public event EventHandler<ForegroundWindowInfo>? WindowTitleChanged { add { } remove { } }
        public event EventHandler<ProcessLifecycleEventArgs>? ProcessLifecycleChanged { add { } remove { } }
        public event EventHandler<IdleTransitionEventArgs>? IdleStateChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? ContinuousActivityTick { add { } remove { } }

        public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public Task SetGuestModeAsync(bool enabled, CancellationToken ct = default) => Task.CompletedTask;
        public void Dispose() { }
    }

    private sealed class FakeSystemControlService : ISystemControlService
    {
        public int LastVolumePercent { get; private set; } = -1;
        public bool LastVolumeMuted { get; private set; }
        public int LastBrightnessPercent { get; private set; } = -1;
        public PowerPlanMode? LastPowerPlan { get; private set; }
        public bool LastFocusAssist { get; private set; }
        public VirtualDesktopDirection? LastDesktopDirection { get; private set; }
        public bool GridArranged { get; private set; }
        public (nint Hwnd, int MonitorIndex)? LastMovedMonitor { get; private set; }
        public Dictionary<nint, bool> TopMostStates { get; } = new();
        public Dictionary<nint, WindowRect> WindowBounds { get; } = new();
        public List<(string Vpn, bool Disconnect)> VpnCalls { get; } = new();
        public List<(List<string> Domains, NetworkBlockAction Action)> DomainCalls { get; } = new();
        public bool VpnConnected { get; private set; }

        public bool SetSystemVolume(int percent, bool mute)
        {
            LastVolumePercent = percent;
            LastVolumeMuted = mute;
            return true;
        }

        public bool SetScreenBrightness(int percent)
        {
            LastBrightnessPercent = percent;
            return true;
        }

        public bool LockWorkstation() => true;
        public bool SuspendSystem() => true;

        public bool SetPowerPlan(PowerPlanMode plan)
        {
            LastPowerPlan = plan;
            return true;
        }

        public bool SetFocusAssist(bool enabled)
        {
            LastFocusAssist = enabled;
            return true;
        }

        public bool SwitchVirtualDesktop(VirtualDesktopDirection direction)
        {
            LastDesktopDirection = direction;
            return true;
        }

        public int ArrangeWindowsGrid(IReadOnlyList<OpenWindowInfo> windows)
        {
            GridArranged = true;
            return windows.Count;
        }

        public bool MoveWindowToMonitor(nint hwnd, int targetMonitorIndex)
        {
            LastMovedMonitor = (hwnd, targetMonitorIndex);
            WindowBounds[hwnd] = new WindowRect(1920, 0, 1280, 720);
            return true;
        }

        public bool SetWindowAlwaysOnTop(nint hwnd, bool enable)
        {
            TopMostStates[hwnd] = enable;
            return true;
        }

        public bool IsWindowAlwaysOnTop(nint hwnd) => TopMostStates.GetValueOrDefault(hwnd, false);

        public WindowRect? ResizeWindowByProfile(nint hwnd, WindowLayoutPreset preset)
        {
            var rect = new WindowRect(100, 100, 900, 650);
            WindowBounds[hwnd] = rect;
            return rect;
        }

        public WindowRect? GetWindowBounds(nint hwnd) =>
            WindowBounds.TryGetValue(hwnd, out var r) ? r : new WindowRect(10, 20, 800, 600);

        public bool SetWindowBounds(nint hwnd, WindowRect rect)
        {
            WindowBounds[hwnd] = rect;
            return true;
        }

        public (bool Success, string Message) ManageVpn(string vpnName, bool disconnect)
        {
            VpnCalls.Add((vpnName, disconnect));
            VpnConnected = !disconnect;
            return (true, disconnect ? "VPN disconnected" : "VPN connected");
        }

        public (bool Success, string Message) SetBlockedDomains(IEnumerable<string> domains, NetworkBlockAction action)
        {
            var list = domains.ToList();
            DomainCalls.Add((list, action));
            return (true, $"{action}:{list.Count}");
        }

        public (bool Success, string? FilePath, string Message) CaptureWindowScreenshot(nint? targetHwnd, string destinationDir)
        {
            Directory.CreateDirectory(destinationDir);
            var file = Path.Combine(destinationDir, "shot.png");
            File.WriteAllBytes(file, new byte[] { 137, 80, 78, 71 });
            return (true, file, "Captured");
        }
    }

    private sealed class FakeSystemEventSource : ISystemEventSource
    {
        public SystemEnvironmentSnapshot Snapshot { get; set; } = new(null, false, 1, 1, false, false);
        public List<string> LastWatchedFolders { get; private set; } = new();
        public bool LastWatchClipboard { get; private set; }
        public bool LastWatchMedia { get; private set; }

        public event EventHandler<WifiStateChangedEventArgs>? WifiChanged;
        public event EventHandler<SystemPowerState>? PowerChanged;
        public event EventHandler<MonitorChangedEventArgs>? ExternalMonitorChanged;
        public event EventHandler<AudioDeviceChangedEventArgs>? AudioDeviceChanged;
        public event EventHandler<SessionSwitchEventArgs>? SessionLockChanged;
        public event EventHandler<UsbDriveEventArgs>? UsbDriveChanged;
        public event EventHandler<WatchedFileEventArgs>? WatchedFileCreated;
        public event EventHandler<string>? ClipboardChanged;
        public event EventHandler<MediaDeviceStateChangedEventArgs>? MediaUsageChanged;

        public void Start(nint windowHandle) { }
        public void Stop() { }
        public void Dispose() { }

        public void UpdateWatches(IEnumerable<string> watchedFolders, bool watchClipboard, bool watchMediaDevices)
        {
            LastWatchedFolders = watchedFolders.ToList();
            LastWatchClipboard = watchClipboard;
            LastWatchMedia = watchMediaDevices;
        }

        public SystemEnvironmentSnapshot GetCurrentSnapshot() => Snapshot;

        public void RaiseWifi(bool connected, string? ssid, string? prev = null)
        {
            Snapshot = Snapshot with { IsWifiConnected = connected, WifiSsid = ssid };
            WifiChanged?.Invoke(this, new WifiStateChangedEventArgs(connected, ssid, prev));
        }

        public void RaisePower(bool onBattery, int percent) => PowerChanged?.Invoke(this, new SystemPowerState(onBattery, percent));

        public void RaiseMonitor(int count, int prev = 1)
        {
            Snapshot = Snapshot with { MonitorCount = count };
            ExternalMonitorChanged?.Invoke(this, new MonitorChangedEventArgs(count, prev));
        }

        public void RaiseAudio(bool connected, int count)
        {
            Snapshot = Snapshot with { AudioOutputCount = count };
            AudioDeviceChanged?.Invoke(this, new AudioDeviceChangedEventArgs(connected, count));
        }

        public void RaiseSessionLock(bool locked) => SessionLockChanged?.Invoke(this, new SessionSwitchEventArgs(locked));
        public void RaiseUsb(string drive) => UsbDriveChanged?.Invoke(this, new UsbDriveEventArgs(drive, true));
        public void RaiseWatchedFile(string folder, string file) => WatchedFileCreated?.Invoke(this, new WatchedFileEventArgs(folder, file));
        public void RaiseClipboard(string text) => ClipboardChanged?.Invoke(this, text);

        public void RaiseMedia(MediaDeviceKind kind, bool active)
        {
            Snapshot = Snapshot with
            {
                IsCameraActive = kind is MediaDeviceKind.Camera or MediaDeviceKind.Any ? active : Snapshot.IsCameraActive,
                IsMicrophoneActive = kind is MediaDeviceKind.Microphone or MediaDeviceKind.Any ? active : Snapshot.IsMicrophoneActive
            };
            MediaUsageChanged?.Invoke(this, new MediaDeviceStateChangedEventArgs(kind, active));
        }
    }

    private static async Task<(
        string TempDir,
        SqliteConnectionFactory Factory,
        AppLogger Logger,
        SettingsService Settings,
        ActivityRepository ActivityRepo,
        RuleRepository RuleRepo,
        ExecutionLogRepository LogRepo,
        VariableService VarService,
        ContextProfileRepository ProfileRepo,
        ContextProfileService ProfileService,
        SecurityGuard Guard,
        FakeNotificationService Notifications,
        FakeConfirmationService Confirmations,
        FakeClipboardService Clipboard,
        FakeWindowDetector WindowDetector,
        FakeSystemControlService SysControl,
        FakeSystemEventSource SysEvents,
        UndoService UndoService,
        ActionExecutor Executor,
        AutomationEngine Engine)> CreateHarnessAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4P3_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
        var factory = new SqliteConnectionFactory(Path.Combine(tempDir, "chronorule.db"));
        await new DatabaseInitializer(factory, logger).InitializeAsync();

        var settings = new SettingsService(new FakeStartupService(), logger, tempDir);
        await settings.LoadAsync();
        settings.Current.StorageDirectory = tempDir;

        var activityRepo = new ActivityRepository(factory);
        var ruleRepo = new RuleRepository(factory);
        var logRepo = new ExecutionLogRepository(factory);
        var varRepo = new VariableRepository(factory);
        var varService = new VariableService(varRepo, logger);
        await varService.InitializeAsync();

        var profileRepo = new ContextProfileRepository(factory);
        var profileService = new ContextProfileService(profileRepo, settings, logger);
        await profileService.InitializeAsync();

        var guard = new SecurityGuard();
        var notifications = new FakeNotificationService();
        var confirmations = new FakeConfirmationService();
        var clipboard = new FakeClipboardService();
        var windowDetector = new FakeWindowDetector();
        var windowControl = new FakeWindowControlService();
        var sysControl = new FakeSystemControlService();
        var sysEvents = new FakeSystemEventSource();

        var undoService = new UndoService(windowControl, clipboard, varService, settings, guard, logger, sysControl, profileService);
        var evaluator = new ConditionEvaluator();
        var executor = new ActionExecutor(
            settings,
            guard,
            notifications,
            confirmations,
            logger,
            windowDetector,
            windowControl,
            clipboard,
            varService,
            sysControl,
            profileService,
            activityRepo);

        var engine = new AutomationEngine(
            ruleRepo,
            logRepo,
            new FakeMonitorService(),
            windowDetector,
            new FakeIdleDetector(),
            settings,
            guard,
            evaluator,
            executor,
            logger,
            activityRepo,
            varService,
            undoService,
            sysEvents,
            profileService,
            windowDetector);

        return (tempDir, factory, logger, settings, activityRepo, ruleRepo, logRepo, varService, profileRepo, profileService, guard, notifications, confirmations, clipboard, windowDetector, sysControl, sysEvents, undoService, executor, engine);
    }

    [Fact]
    public async Task DatabaseInitializer_SchemaV6_SeedsDefaultContextProfiles_AndSettingsPersist()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var profiles = await h.ProfileService.GetAllAsync();
            Assert.True(profiles.Count >= 4);
            Assert.Contains(profiles, p => p.IsDefault && p.Name.Contains("General", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(profiles, p => p.Name.Contains("Trabajo", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(profiles, p => p.Name.Contains("Reuniones", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(profiles, p => p.AutoMatchOnlyOnBattery);

            var custom = new ContextProfile
            {
                Name = "Estudio Nocturno",
                Description = "Foco sin distracciones",
                SuppressNotifications = true,
                AutoMatchWifiSsids = "UniWifi",
                AutoMatchTimeStart = "20:00",
                AutoMatchTimeEnd = "23:30"
            };
            await h.ProfileService.SaveProfileAsync(custom);
            var reloaded = await h.ProfileService.GetAllAsync();
            Assert.Contains(reloaded, p => p.Id == custom.Id && p.AutoMatchWifiSsids == "UniWifi" && p.SuppressNotifications);

            var updated = h.Settings.Current.Clone();
            updated.AutoSwitchContextProfiles = false;
            updated.FocusAssistEnabled = true;
            updated.DefaultWebhookUrl = "https://hooks.example.com/test";
            updated.SmtpHost = "smtp.example.com";
            updated.SmtpPort = 465;
            await h.Settings.SaveAsync(updated);

            var rehydrated = new SettingsService(new FakeStartupService(), h.Logger, h.TempDir);
            await rehydrated.LoadAsync();
            Assert.False(rehydrated.Current.AutoSwitchContextProfiles);
            Assert.True(rehydrated.Current.FocusAssistEnabled);
            Assert.Equal("https://hooks.example.com/test", rehydrated.Current.DefaultWebhookUrl);
            Assert.Equal("smtp.example.com", rehydrated.Current.SmtpHost);
            Assert.Equal(465, rehydrated.Current.SmtpPort);
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void AutomationRegistry_RegistersAllPart3TriggersConditionsAndActions()
    {
        var registry = new AutomationRegistry();

        Assert.Equal(23, registry.GetTriggers().Count);
        Assert.Equal(18, registry.GetConditions().Count);
        Assert.Equal(44, registry.GetActions().Count);

        foreach (TriggerType t in Enum.GetValues<TriggerType>())
        {
            Assert.NotNull(registry.FindTrigger(t));
        }
        foreach (ConditionType c in Enum.GetValues<ConditionType>())
        {
            Assert.NotNull(registry.FindCondition(c));
        }
        foreach (ActionType a in Enum.GetValues<ActionType>())
        {
            Assert.NotNull(registry.FindAction(a));
        }
    }

    [Fact]
    public async Task ContextProfileService_AutoSwitchesByCriteria_AndReturnsToDefaultWhenCleared()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var profiles = await h.ProfileService.GetAllAsync();
            var defaultProfile = profiles.First(p => p.IsDefault);
            Assert.Equal(defaultProfile.Id, h.ProfileService.ActiveProfile?.Id);

            var events = new List<ContextProfileChangedEventArgs>();
            h.ProfileService.ActiveProfileChanged += (_, e) => events.Add(e);

            // Meeting profile should match Camera/Mic active with higher priority
            await h.ProfileService.EvaluateAutoSwitchAsync(
                wifiSsid: null,
                runningProcesses: Array.Empty<string>(),
                isOnBattery: false,
                externalMonitorCount: 1,
                isMediaActive: true,
                nowLocal: DateTime.Now);

            Assert.Contains("Reuniones", h.ProfileService.ActiveProfile?.Name ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.Single(events);
            Assert.True(events[0].IsAutomaticSwitch);

            // When camera/mic turns off and no other context matches, returns automatically to default profile
            await h.ProfileService.EvaluateAutoSwitchAsync(
                wifiSsid: null,
                runningProcesses: Array.Empty<string>(),
                isOnBattery: false,
                externalMonitorCount: 1,
                isMediaActive: false,
                nowLocal: DateTime.Now);

            Assert.Equal(defaultProfile.Id, h.ProfileService.ActiveProfile?.Id);
            Assert.Equal(2, events.Count);
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task ConditionEvaluator_EvaluatesPart3Conditions_AndVariableIsEmptyOperators()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var profiles = await h.ProfileService.GetAllAsync();
            var workProfile = profiles.First(p => p.Name.Contains("Trabajo", StringComparison.OrdinalIgnoreCase));

            await h.VarService.SetAsync(VariableScope.Global, "tag", VariableDataType.Text, "alpha");
            await h.VarService.SetAsync(VariableScope.Global, "blank", VariableDataType.Text, "");

            var ctx = new AutomationContext
            {
                VariableService = h.VarService,
                ActiveContextProfileId = workProfile.Id,
                ActiveContextProfileName = workProfile.Name,
                IsWifiConnected = true,
                CurrentWifiSsid = "Office-5G",
                IsOnBattery = true,
                BatteryPercent = 18,
                IsCameraActive = true
            };

            var rule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Part3 Condition Check",
                ConditionMatchMode = ConditionMatchMode.All,
                Conditions = new List<ConditionConfig>
                {
                    new() { Type = ConditionType.ContextProfileActive, TargetContextProfileId = workProfile.Id, TargetContextProfileName = workProfile.Name },
                    new() { Type = ConditionType.WifiSsidMatches, TargetWifiSsid = "Office" },
                    new() { Type = ConditionType.BatteryOrPowerState, ExpectPluggedIn = false, BatteryPercentThreshold = 20 },
                    new() { Type = ConditionType.CameraOrMicActive, MediaKind = MediaDeviceKind.Camera },
                    new() { Type = ConditionType.VariableMatches, VariableScope = VariableScope.Global, VariableKey = "tag", VariableOperator = VariableCompareOperator.IsNotEmpty },
                    new() { Type = ConditionType.VariableMatches, VariableScope = VariableScope.Global, VariableKey = "blank", VariableOperator = VariableCompareOperator.IsEmpty }
                }
            };

            var eval = new ConditionEvaluator();
            bool passed = eval.EvaluateAllWithTrace(rule, ctx, out var failedReason, out var trace);
            Assert.True(passed, failedReason);
            Assert.Equal(6, trace.Count);
            Assert.All(trace, t => Assert.True(t.Passed));
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public void SecurityGuard_ValidatesPart3TriggersAndActions()
    {
        var guard = new SecurityGuard();

        Assert.False(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.SetSystemVolume, VolumePercent = 140 }, false).IsValid);
        Assert.False(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.MoveWindowToMonitor, TargetMonitorIndex = 0 }, false).IsValid);
        Assert.False(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.MoveFile, SourceFilePath = @"C:\Windows\System32\cmd.exe", DestinationPath = @"C:\Temp\a.exe" }, false).IsValid);
        Assert.False(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.CleanTempFiles, CleanMaxAgeHours = 0 }, false).IsValid);
        Assert.False(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.BlockSiteTemporarily, BlockedDomains = "not a domain!!" }, false).IsValid);
        Assert.False(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.SendEmailSummary, EmailRecipient = "invalid-email", EmailSubject = "Hola" }, false).IsValid);
        Assert.False(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.WriteCalendarEvent, CalendarEventTitle = "", CalendarDurationMinutes = 30 }, false).IsValid);

        Assert.True(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.BlockSiteTemporarily, BlockedDomains = "youtube.com, reddit.com" }, false).IsValid);
        Assert.True(guard.ValidateActionDefinition(new ActionConfig { Type = ActionType.SendEmailSummary, EmailRecipient = "team@example.com", EmailSubject = "Resumen" }, false).IsValid);
    }

    [Fact]
    public async Task FileActions_MoveCopyRenameOrganizeDailyFolderCleanTemp_AndUndo()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var rule = new AutomationRule { Id = Guid.NewGuid(), Name = "File Ops Rule" };
            var ctx = new AutomationContext { NowLocal = new DateTime(2026, 11, 25, 14, 30, 0), NowUtc = DateTime.UtcNow };

            var inbox = Path.Combine(h.TempDir, "Inbox");
            var archive = Path.Combine(h.TempDir, "Archive");
            Directory.CreateDirectory(inbox);
            Directory.CreateDirectory(archive);

            var srcFile = Path.Combine(inbox, "report.txt");
            await File.WriteAllTextAsync(srcFile, "contenido");

            // 1. Copy
            var copyRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.CopyFile,
                SourceFilePath = srcFile,
                DestinationPath = Path.Combine(archive, "report_copy.txt")
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, copyRes.Status);
            Assert.True(File.Exists(Path.Combine(archive, "report_copy.txt")));

            // 2. Move + Undo
            var moveRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.MoveFile,
                SourceFilePath = srcFile,
                DestinationPath = archive
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, moveRes.Status);
            Assert.False(File.Exists(srcFile));
            var movedPath = Path.Combine(archive, "report.txt");
            Assert.True(File.Exists(movedPath));
            Assert.NotNull(moveRes.UndoRecord);

            h.UndoService.RegisterUndoAction(moveRes.UndoRecord!);
            var undoMove = await h.UndoService.UndoLatestAsync();
            Assert.True(undoMove.Success);
            Assert.True(File.Exists(srcFile));
            Assert.False(File.Exists(movedPath));

            // 3. Rename
            var renameRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.RenameFile,
                SourceFilePath = srcFile,
                RenamePattern = "renamed_report"
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, renameRes.Status);
            var renamedPath = Path.Combine(inbox, "renamed_report.txt");
            Assert.True(File.Exists(renamedPath));

            // 4. CreateDailyFolder
            var dailyRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.CreateDailyFolder,
                FolderPath = h.TempDir
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, dailyRes.Status);
            Assert.True(Directory.Exists(Path.Combine(h.TempDir, "2026-11-25")));

            // 5. OrganizeFolderByRules + Undo
            var messyDir = Path.Combine(h.TempDir, "DownloadsTest");
            Directory.CreateDirectory(messyDir);
            var docFile = Path.Combine(messyDir, "manual.pdf");
            var imgFile = Path.Combine(messyDir, "foto.png");
            await File.WriteAllTextAsync(docFile, "pdf");
            await File.WriteAllTextAsync(imgFile, "png");

            var orgRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.OrganizeFolderByRules,
                FolderPath = messyDir
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, orgRes.Status);
            Assert.False(File.Exists(docFile));
            Assert.False(File.Exists(imgFile));
            Assert.NotNull(orgRes.UndoRecord);

            h.UndoService.RegisterUndoAction(orgRes.UndoRecord!);
            var undoOrg = await h.UndoService.UndoLatestAsync();
            Assert.True(undoOrg.Success);
            Assert.True(File.Exists(docFile));
            Assert.True(File.Exists(imgFile));

            // 6. CleanTempFiles with Confirmation denied vs allowed
            var tempCleanDir = Path.Combine(h.TempDir, "TempClean");
            Directory.CreateDirectory(tempCleanDir);
            var staleFile = Path.Combine(tempCleanDir, "old.tmp");
            await File.WriteAllTextAsync(staleFile, "stale");
            File.SetLastWriteTimeUtc(staleFile, DateTime.UtcNow.AddHours(-48));

            h.Confirmations.Result = false;
            var blockedClean = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.CleanTempFiles,
                FolderPath = tempCleanDir,
                CleanMaxAgeHours = 24,
                RequireConfirmation = true
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Blocked, blockedClean.Status);
            Assert.True(File.Exists(staleFile));

            h.Confirmations.Result = true;
            var okClean = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.CleanTempFiles,
                FolderPath = tempCleanDir,
                CleanMaxAgeHours = 24,
                RequireConfirmation = true
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, okClean.Status);
            Assert.False(File.Exists(staleFile));
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task CommunicationAndTextActions_CalendarJournalClipboardAndEmailOutbox()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var rule = new AutomationRule { Id = Guid.NewGuid(), Name = "Comms Rule" };
            var ctx = new AutomationContext
            {
                NowLocal = new DateTime(2026, 11, 25, 18, 0, 0),
                NowUtc = new DateTime(2026, 11, 25, 21, 0, 0, DateTimeKind.Utc),
                ActiveContextProfileName = "Trabajo / Foco",
                ForegroundWindow = new ForegroundWindowInfo
                {
                    ProcessName = "code",
                    ApplicationName = "VS Code",
                    WindowTitle = "Program.cs"
                },
                DailyActiveDuration = TimeSpan.FromMinutes(95)
            };

            // 1. WriteCalendarEvent (.ics)
            var calRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.WriteCalendarEvent,
                CalendarEventTitle = "Cierre de jornada",
                CalendarDurationMinutes = 30
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, calRes.Status);
            var icsPath = calRes.OutputData!["ics_path"];
            Assert.True(File.Exists(icsPath));
            var icsContent = await File.ReadAllTextAsync(icsPath);
            Assert.Contains("BEGIN:VCALENDAR", icsContent);
            Assert.Contains("SUMMARY:Cierre de jornada", icsContent);

            // 2. WriteDailyJournalTemplate (.md)
            var journalRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.WriteDailyJournalTemplate,
                NoteContent = "Perfil={profile} App={app}"
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, journalRes.Status);
            var journalContent = await File.ReadAllTextAsync(journalRes.OutputData!["journal_path"]);
            Assert.Contains("Perfil=Trabajo / Foco App=VS Code", journalContent);

            // 3. CopyDailyStatsToClipboard + Undo
            h.Clipboard.CurrentText = "before-stats";
            var statsRes = await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.CopyDailyStatsToClipboard }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, statsRes.Status);
            Assert.Contains("Trabajo / Foco", h.Clipboard.CurrentText);
            Assert.NotNull(statsRes.UndoRecord);

            h.UndoService.RegisterUndoAction(statsRes.UndoRecord!);
            var undoClip = await h.UndoService.UndoLatestAsync();
            Assert.True(undoClip.Success);
            Assert.Equal("before-stats", h.Clipboard.CurrentText);

            // 4. SendEmailSummary without SMTP configured -> writes .eml draft in Outbox
            var emailRes = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.SendEmailSummary,
                EmailRecipient = "user@example.com",
                EmailSubject = "Resumen {date}",
                EmailBodyTemplate = "Tiempo activo hoy"
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Warning, emailRes.Status);
            Assert.True(File.Exists(emailRes.OutputData!["draft_path"]));
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task SystemWindowNetworkProfileActions_FocusAssistSuppression_AndAll7UndoCommands()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var rule = new AutomationRule { Id = Guid.NewGuid(), Name = "Sys & Undo Rule" };
            nint hwnd = new(4242);
            h.WindowDetector.CurrentWindow = new ForegroundWindowInfo
            {
                WindowHandle = hwnd,
                ProcessName = "notepad",
                ApplicationName = "Notepad",
                WindowTitle = "Notes.txt"
            };
            h.WindowDetector.Windows = new List<OpenWindowInfo>
            {
                new() { WindowHandle = hwnd, ProcessName = "notepad", WindowTitle = "Notes.txt" }
            };
            var ctx = new AutomationContext
            {
                NowLocal = DateTime.Now,
                NowUtc = DateTime.UtcNow,
                ForegroundWindow = h.WindowDetector.CurrentWindow,
                OpenWindows = h.WindowDetector.Windows
            };

            // System controls
            Assert.Equal(ExecutionStatus.Success, (await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.SetSystemVolume, VolumePercent = 35 }, rule, ctx, CancellationToken.None)).Status);
            Assert.Equal(35, h.SysControl.LastVolumePercent);

            Assert.Equal(ExecutionStatus.Success, (await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.SetScreenBrightness, BrightnessPercent = 70 }, rule, ctx, CancellationToken.None)).Status);
            Assert.Equal(70, h.SysControl.LastBrightnessPercent);

            Assert.Equal(ExecutionStatus.Success, (await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.SetPowerPlan, PowerPlan = PowerPlanMode.PowerSaver }, rule, ctx, CancellationToken.None)).Status);
            Assert.Equal(PowerPlanMode.PowerSaver, h.SysControl.LastPowerPlan);

            // Focus Assist + notification suppression + Undo
            var faRes = await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.SetFocusAssistMode, FocusAssistEnable = true }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, faRes.Status);
            Assert.True(h.Settings.Current.FocusAssistEnabled);
            Assert.NotNull(faRes.UndoRecord);

            var suppressedNotif = await h.Executor.ExecuteAsync(new ActionConfig
            {
                Type = ActionType.ShowNotification,
                NotificationTitle = "Ping",
                NotificationMessage = "Should be silenced"
            }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Skipped, suppressedNotif.Status);
            Assert.Empty(h.Notifications.Notifications);

            h.UndoService.RegisterUndoAction(faRes.UndoRecord!);
            Assert.True((await h.UndoService.UndoLatestAsync()).Success);
            Assert.False(h.Settings.Current.FocusAssistEnabled);

            // MoveWindowToMonitor + Undo RestoreWindowBounds
            var moveWinRes = await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.MoveWindowToMonitor, TargetMonitorIndex = 2 }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, moveWinRes.Status);
            Assert.Equal(1920, h.SysControl.WindowBounds[hwnd].Left);
            h.UndoService.RegisterUndoAction(moveWinRes.UndoRecord!);
            Assert.True((await h.UndoService.UndoLatestAsync()).Success);
            Assert.Equal(10, h.SysControl.WindowBounds[hwnd].Left);

            // ToggleWindowAlwaysOnTop + Undo ToggleAlwaysOnTopBack
            var topRes = await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.ToggleWindowAlwaysOnTop }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, topRes.Status);
            Assert.True(h.SysControl.TopMostStates[hwnd]);
            h.UndoService.RegisterUndoAction(topRes.UndoRecord!);
            Assert.True((await h.UndoService.UndoLatestAsync()).Success);
            Assert.False(h.SysControl.TopMostStates[hwnd]);

            // ArrangeWindowsGrid & ResizeWindowByProfile
            Assert.Equal(ExecutionStatus.Success, (await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.ArrangeWindowsGrid }, rule, ctx, CancellationToken.None)).Status);
            Assert.True(h.SysControl.GridArranged);
            Assert.Equal(ExecutionStatus.Success, (await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.ResizeWindowByProfile, WindowLayout = WindowLayoutPreset.RightHalf }, rule, ctx, CancellationToken.None)).Status);

            // VPN + Undo DisconnectVpn
            var vpnRes = await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.ManageVpnConnection, VpnName = "WorkVPN", VpnDisconnect = false }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, vpnRes.Status);
            Assert.True(h.SysControl.VpnConnected);
            h.UndoService.RegisterUndoAction(vpnRes.UndoRecord!);
            Assert.True((await h.UndoService.UndoLatestAsync()).Success);
            Assert.False(h.SysControl.VpnConnected);

            // BlockSiteTemporarily + Undo UnblockSites
            var blockRes = await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.BlockSiteTemporarily, BlockedDomains = "example.com", NetworkBlockAction = NetworkBlockAction.Block, BlockDurationMinutes = 5 }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, blockRes.Status);
            h.UndoService.RegisterUndoAction(blockRes.UndoRecord!);
            Assert.True((await h.UndoService.UndoLatestAsync()).Success);
            Assert.Equal(NetworkBlockAction.Allow, h.SysControl.DomainCalls[^1].Action);

            // SwitchContextProfile + Undo SwitchProfileBack
            var allProfiles = await h.ProfileService.GetAllAsync();
            var defaultProfile = allProfiles.First(p => p.IsDefault);
            var workProfile = allProfiles.First(p => !p.IsDefault);
            var swRes = await h.Executor.ExecuteAsync(new ActionConfig { Type = ActionType.SwitchContextProfile, TargetContextProfileId = workProfile.Id }, rule, ctx, CancellationToken.None);
            Assert.Equal(ExecutionStatus.Success, swRes.Status);
            Assert.Equal(workProfile.Id, h.ProfileService.ActiveProfile?.Id);
            h.UndoService.RegisterUndoAction(swRes.UndoRecord!);
            Assert.True((await h.UndoService.UndoLatestAsync()).Success);
            Assert.Equal(defaultProfile.Id, h.ProfileService.ActiveProfile?.Id);
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task AutomationEngine_HandlesPart3EventTriggers()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var watchedDir = Path.Combine(h.TempDir, "Watched");
            Directory.CreateDirectory(watchedDir);

            var wifiRule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Wi-Fi Office Rule",
                IsEnabled = true,
                CooldownSeconds = 0,
                Trigger = new TriggerConfig { Type = TriggerType.WifiChanged, WifiMode = WifiTriggerMode.SpecificSsid, TargetWifiSsid = "Office-5G" },
                Actions = new List<ActionConfig>
                {
                    new() { Type = ActionType.SetVariable, VariableScope = VariableScope.Global, VariableKey = "wifi_hits", VariableDataType = VariableDataType.Number, VariableValue = "1" }
                }
            };

            var fileRule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Watched Folder Rule",
                IsEnabled = true,
                CooldownSeconds = 0,
                Trigger = new TriggerConfig { Type = TriggerType.WatchedFolderFileCreated, WatchedFolderPath = watchedDir, WatchedFileExtension = ".pdf" },
                Actions = new List<ActionConfig>
                {
                    new() { Type = ActionType.SetVariable, VariableScope = VariableScope.Global, VariableKey = "pdf_file", VariableDataType = VariableDataType.Text, VariableValue = "{file_name}" }
                }
            };

            var mediaRule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Camera Active Rule",
                IsEnabled = true,
                CooldownSeconds = 0,
                Trigger = new TriggerConfig { Type = TriggerType.CameraOrMicActiveChanged, MediaKind = MediaDeviceKind.Camera, MediaExpectActive = true },
                Actions = new List<ActionConfig>
                {
                    new() { Type = ActionType.SetVariable, VariableScope = VariableScope.Global, VariableKey = "cam_on", VariableDataType = VariableDataType.Boolean, VariableValue = "true" }
                }
            };

            await h.RuleRepo.SaveAsync(wifiRule);
            await h.RuleRepo.SaveAsync(fileRule);
            await h.RuleRepo.SaveAsync(mediaRule);

            var executedIds = new HashSet<Guid>();
            var allFired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            h.Engine.RuleExecuted += (_, log) =>
            {
                lock (executedIds)
                {
                    if (log.RuleId == wifiRule.Id || log.RuleId == fileRule.Id || log.RuleId == mediaRule.Id)
                    {
                        executedIds.Add(log.RuleId);
                        if (executedIds.Count >= 3) allFired.TrySetResult(true);
                    }
                }
            };

            await h.Engine.StartAsync();

            Assert.Contains(watchedDir, h.SysEvents.LastWatchedFolders);
            Assert.True(h.SysEvents.LastWatchMedia);

            h.SysEvents.RaiseWifi(true, "Office-5G");
            h.SysEvents.RaiseWatchedFile(watchedDir, Path.Combine(watchedDir, "invoice.pdf"));
            h.SysEvents.RaiseMedia(MediaDeviceKind.Camera, true);

            var completed = await Task.WhenAny(allFired.Task, Task.Delay(5000));
            Assert.Same(allFired.Task, completed);

            Assert.Equal("1", await h.VarService.TryGetValueAsync(VariableScope.Global, "wifi_hits"));
            Assert.Equal("invoice.pdf", await h.VarService.TryGetValueAsync(VariableScope.Global, "pdf_file"));
            Assert.Equal("true", await h.VarService.TryGetValueAsync(VariableScope.Global, "cam_on"));
        }
        finally
        {
            await h.Engine.StopAsync();
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }
}
