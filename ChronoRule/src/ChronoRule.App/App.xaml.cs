using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.ViewModels;
using ChronoRule.App.Views;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;
using ChronoRule.Core.Services;

namespace ChronoRule.App;

public partial class App : System.Windows.Application
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();

    private Mutex? _singleInstanceMutex;
    private TrayIconService? _trayIconService;
    private GlobalHotkeyService? _hotkeyService;
    private Win32WindowEventSource? _windowEventSource;
    private Win32SystemEventSource? _systemEventSource;
    private IActivityMonitorService? _monitorService;
    private IAutomationEngine? _automationEngine;
    private BreakReminderService? _breakReminderService;
    private ILocalApiServerService? _localApiService;
    private CancellationTokenSource? _maintenanceCts;
    private CancellationTokenSource? _ipcCts;
    private IAppLogger? _logger;
    private MainWindow? _mainWindow;
    private MainViewModel? _mainViewModel;
    private bool _isCommandPaletteOpen;
    private bool _isExiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (CliCommandProcessor.IsCliInvocation(e.Args))
        {
            AttachConsole(-1);
            int exitCode = 0;
            try
            {
                var req = CliCommandProcessor.ParseArgs(e.Args);
                var resp = await CliCommandProcessor.TrySendToRunningInstanceAsync(req)
                    ?? await CliCommandProcessor.RunOfflineCliAsync(e.Args);

                bool wantJson = e.Args.Any(a => string.Equals(a, "--json", StringComparison.OrdinalIgnoreCase));
                var text = wantJson && !string.IsNullOrWhiteSpace(resp.JsonPayload)
                    ? resp.JsonPayload
                    : resp.OutputText;

                if (resp.Success)
                {
                    Console.WriteLine(text);
                }
                else
                {
                    Console.Error.WriteLine(text);
                }

                exitCode = resp.ExitCode;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"CLI error: {ex.Message}");
                exitCode = 99;
            }
            finally
            {
                FreeConsole();
            }

            Environment.ExitCode = exitCode;
            Shutdown(exitCode);
            return;
        }

        _singleInstanceMutex = new Mutex(true, "ChronoRule_SingleInstance_Mutex_v1", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show(
                LocalizationManager.Get("App_AlreadyRunning"),
                "ChronoRule v.4",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            _logger?.Error("App.Dispatcher", "Excepción no controlada en UI.", args.Exception);
            args.Handled = true;
            System.Windows.MessageBox.Show(
                $"{LocalizationManager.Get("App_UnexpectedError")}\n{args.Exception.Message}",
                "ChronoRule v.4",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        };

        try
        {
            var baseDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ChronoRule");
            Directory.CreateDirectory(baseDir);

            var logger = new AppLogger(Path.Combine(baseDir, "Logs"));
            _logger = logger;

            var startupService = new RegistryStartupService(logger);
            var settingsService = new SettingsService(startupService, logger, baseDir);
            await settingsService.LoadAsync();

            var themeService = new ThemeService();
            themeService.Apply(settingsService.Current);

            var dbPath = Path.Combine(settingsService.Current.StorageDirectory, "chronorule.db");
            var connectionFactory = new SqliteConnectionFactory(dbPath);
            var dbInitializer = new DatabaseInitializer(connectionFactory, logger);
            await dbInitializer.InitializeAsync();

            var categoryRepo = new CategoryRepository(connectionFactory);
            var activityRepo = new ActivityRepository(connectionFactory);
            var ruleRepo = new RuleRepository(connectionFactory);
            var logRepo = new ExecutionLogRepository(connectionFactory);
            var variableRepo = new VariableRepository(connectionFactory);
            var contextProfileRepo = new ContextProfileRepository(connectionFactory);

            var windowDetector = new Win32WindowDetector(logger);
            var windowEventSource = new Win32WindowEventSource(logger);
            _windowEventSource = windowEventSource;
            var idleDetector = new Win32IdleDetector();
            var securityGuard = new SecurityGuard();
            var clipboardService = new WpfClipboardService();

            var variableService = new VariableService(variableRepo, logger);
            await variableService.InitializeAsync();

            var contextProfileService = new ContextProfileService(contextProfileRepo, settingsService, logger);
            await contextProfileService.InitializeAsync();

            var systemControlService = new Win32SystemControlService(settingsService, logger);
            var systemEventSource = new Win32SystemEventSource(logger, windowDetector);
            _systemEventSource = systemEventSource;

            var undoService = new UndoService(
                windowDetector,
                clipboardService,
                variableService,
                settingsService,
                securityGuard,
                logger,
                systemControlService,
                contextProfileService);

            var monitorService = new ActivityMonitorService(
                windowDetector,
                idleDetector,
                activityRepo,
                categoryRepo,
                settingsService,
                logger,
                windowEventSource,
                windowDetector);
            _monitorService = monitorService;

            var trayService = new TrayIconService();
            _trayIconService = trayService;

            var notificationService = new WpfNotificationService(trayService, logger);
            var confirmationService = new WpfConfirmationService();

            _breakReminderService = new BreakReminderService(monitorService, settingsService, notificationService);

            var pluginService = new PluginService(
                connectionFactory,
                settingsService,
                securityGuard,
                logger,
                notificationService,
                variableService);
            await pluginService.ReloadPluginsAsync();

            var conditionEvaluator = new ConditionEvaluator(pluginService);
            var actionExecutor = new ActionExecutor(
                settingsService,
                securityGuard,
                notificationService,
                confirmationService,
                logger,
                windowDetector,
                windowDetector,
                clipboardService,
                variableService,
                systemControlService,
                contextProfileService,
                activityRepo,
                pluginService);

            var automationEngine = new AutomationEngine(
                ruleRepo,
                logRepo,
                monitorService,
                windowDetector,
                idleDetector,
                settingsService,
                securityGuard,
                conditionEvaluator,
                actionExecutor,
                logger,
                activityRepo,
                variableService,
                undoService,
                systemEventSource,
                contextProfileService,
                windowDetector);
            _automationEngine = automationEngine;

            var diagnosticsService = new RuleDiagnosticsService(securityGuard);
            var simulatorService = new RuleSimulatorService(activityRepo, conditionEvaluator, variableService, contextProfileService);
            var nlpParser = new NaturalLanguageRuleParser(settingsService, securityGuard);
            var packageService = new RulePackageService(ruleRepo, contextProfileRepo, securityGuard, settingsService);
            var localApiService = new LocalApiServerService(ruleRepo, automationEngine, simulatorService, contextProfileService, monitorService, logger);
            _localApiService = localApiService;

            var dataPortabilityService = new DataPortabilityService(
                categoryRepo,
                activityRepo,
                ruleRepo,
                settingsService,
                securityGuard,
                logger,
                variableRepo);

            var healthService = new AppHealthService(
                activityRepo,
                monitorService,
                settingsService,
                logger,
                dbPath,
                windowDetector);

            var backupService = new BackupService(
                categoryRepo,
                activityRepo,
                ruleRepo,
                settingsService,
                securityGuard,
                logger,
                variableRepo);

            var hotkeyService = new GlobalHotkeyService(logger);
            _hotkeyService = hotkeyService;

            var focusAnalytics = new FocusAnalyticsService(activityRepo, settingsService, securityGuard);
            var usageReportService = new UsageReportService(activityRepo, focusAnalytics, settingsService, securityGuard, notificationService, logger);

            var dashboardVm = new DashboardViewModel(
                activityRepo,
                ruleRepo,
                logRepo,
                monitorService,
                automationEngine,
                settingsService,
                focusAnalytics,
                healthService,
                contextProfileService);
            var activityVm = new ActivityViewModel(activityRepo, categoryRepo, logger, clipboardService);
            var statisticsVm = new StatisticsViewModel(
                activityRepo,
                categoryRepo,
                settingsService,
                logger,
                focusAnalytics,
                usageReportService);
            var automationsVm = new AutomationsViewModel(
                ruleRepo,
                automationEngine,
                securityGuard,
                logger,
                windowDetector,
                variableRepo,
                contextProfileService,
                simulatorService,
                diagnosticsService,
                nlpParser,
                packageService,
                pluginService,
                settingsService);
            var historyVm = new ExecutionHistoryViewModel(logRepo, ruleRepo, logger, clipboardService, undoService: undoService);
            var settingsVm = new SettingsViewModel(
                settingsService,
                categoryRepo,
                dataPortabilityService,
                automationEngine,
                themeService,
                logger,
                healthService,
                backupService,
                monitorService,
                activityRepo,
                variableService,
                hotkeyService,
                contextProfileService,
                pluginService,
                localApiService,
                usageReportService,
                () => _ = Dispatcher.InvokeAsync(() => OpenOnboardingWizardAsync()));

            var mainVm = new MainViewModel(
                dashboardVm,
                activityVm,
                statisticsVm,
                automationsVm,
                historyVm,
                settingsVm,
                monitorService,
                automationEngine,
                settingsService,
                themeService,
                undoService,
                contextProfileService);
            _mainViewModel = mainVm;

            activityVm.SetCreateRuleHandler(mainVm.OpenRuleEditorFromDraftAsync);
            historyVm.SetCreateRuleHandler(mainVm.OpenRuleEditorFromDraftAsync);
            statisticsVm.SetCreateRuleHandler(mainVm.OpenRuleEditorFromDraftAsync);
            dashboardVm.SetCreateRuleHandler(mainVm.OpenRuleEditorFromDraftAsync);

            async Task OpenOnboardingWizardAsync()
            {
                ShowMainWindow();
                var wizardVm = new WelcomeWizardViewModel(
                    contextProfileService,
                    ruleRepo,
                    automationEngine,
                    settingsService,
                    securityGuard,
                    logger);
                var wizardWin = new WelcomeWizardWindow(wizardVm)
                {
                    Owner = _mainWindow
                };
                if (wizardWin.ShowDialog() == true)
                {
                    await mainVm.RefreshContextProfilesAsync();
                    await mainVm.RefreshCurrentSectionAsync();
                    trayService.UpdateStates(
                        monitorService.IsRunning,
                        automationEngine.IsRunning,
                        monitorService.IsGuestMode,
                        automationEngine.IsPanicPaused,
                        contextProfileService.ActiveProfile?.Name);
                }
            }

            async Task OpenCommandPaletteAsync()
            {
                if (_isCommandPaletteOpen) return;
                _isCommandPaletteOpen = true;
                try
                {
                    ShowMainWindow();
                    var items = await BuildCommandPaletteItemsAsync(
                        mainVm,
                        ruleRepo,
                        contextProfileService,
                        automationEngine,
                        healthService,
                        backupService,
                        usageReportService,
                        settingsService);
                    var paletteVm = new CommandPaletteViewModel(items);
                    var win = new CommandPaletteWindow(paletteVm)
                    {
                        Owner = _mainWindow
                    };
                    win.ShowDialog();
                }
                finally
                {
                    _isCommandPaletteOpen = false;
                }
            }

            mainVm.SetOpenCommandPaletteHandler(() => _ = Dispatcher.InvokeAsync(OpenCommandPaletteAsync));
            dashboardVm.SetOpenCommandPaletteHandler(() => _ = Dispatcher.InvokeAsync(OpenCommandPaletteAsync));

            _mainWindow = new MainWindow(mainVm, settingsService, ExitApplicationAsync, hotkeyService);
            hotkeyService.PanicHotkeyPressed += async (_, _) => await Dispatcher.InvokeAsync(mainVm.TogglePanicAsync);
            hotkeyService.CommandPaletteHotkeyPressed += async (_, _) => await Dispatcher.InvokeAsync(OpenCommandPaletteAsync);
            hotkeyService.GuestModeHotkeyPressed += async (_, _) => await Dispatcher.InvokeAsync(mainVm.ToggleGuestModeAsync);
            hotkeyService.CycleProfileHotkeyPressed += async (_, _) => await Dispatcher.InvokeAsync(mainVm.CycleContextProfileAsync);
            hotkeyService.ToggleAutomationHotkeyPressed += async (_, _) => await Dispatcher.InvokeAsync(mainVm.ToggleAutomationAsync);

            settingsService.SettingsChanged += (_, updated) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!_isExiting)
                    {
                        hotkeyService.ApplySettings(updated);
                    }
                });
                _ = localApiService.ApplySettingsAsync(updated);
            };

            var mainHwnd = new System.Windows.Interop.WindowInteropHelper(_mainWindow).EnsureHandle();

            trayService.Initialize(
                openWindowAction: ShowMainWindow,
                toggleMonitoringAction: async () => await mainVm.ToggleMonitoringAsync(),
                toggleAutomationAction: async () => await mainVm.ToggleAutomationAsync(),
                exitAction: async () => await ExitApplicationAsync(),
                toggleGuestModeAction: async () => await mainVm.ToggleGuestModeAsync(),
                togglePanicAction: async () => await mainVm.TogglePanicAsync(),
                cycleContextProfileAction: async () => await mainVm.CycleContextProfileAsync());

            monitorService.MonitoringStateChanged += (_, running) =>
                Dispatcher.Invoke(() => trayService.UpdateStates(running, automationEngine.IsRunning, monitorService.IsGuestMode, automationEngine.IsPanicPaused, contextProfileService.ActiveProfile?.Name));
            monitorService.GuestModeChanged += (_, guest) =>
                Dispatcher.Invoke(() => trayService.UpdateStates(monitorService.IsRunning, automationEngine.IsRunning, guest, automationEngine.IsPanicPaused, contextProfileService.ActiveProfile?.Name));
            automationEngine.EngineStateChanged += (_, running) =>
                Dispatcher.Invoke(() => trayService.UpdateStates(monitorService.IsRunning, running, monitorService.IsGuestMode, automationEngine.IsPanicPaused, contextProfileService.ActiveProfile?.Name));
            automationEngine.PanicStateChanged += (_, paused) =>
                Dispatcher.Invoke(() => trayService.UpdateStates(monitorService.IsRunning, automationEngine.IsRunning, monitorService.IsGuestMode, paused, contextProfileService.ActiveProfile?.Name));
            contextProfileService.ActiveProfileChanged += (_, args) =>
                Dispatcher.Invoke(() => trayService.UpdateStates(monitorService.IsRunning, automationEngine.IsRunning, monitorService.IsGuestMode, automationEngine.IsPanicPaused, args.CurrentProfile.Name));
            settingsVm.ContextProfilesUpdated += async (_, _) =>
            {
                await mainVm.RefreshContextProfilesAsync();
                Dispatcher.Invoke(() => trayService.UpdateStates(
                    monitorService.IsRunning,
                    automationEngine.IsRunning,
                    monitorService.IsGuestMode,
                    automationEngine.IsPanicPaused,
                    contextProfileService.ActiveProfile?.Name));
            };

            systemEventSource.Start(mainHwnd);
            await monitorService.StartAsync();
            await automationEngine.StartAsync();
            await localApiService.ApplySettingsAsync(settingsService.Current);

            var cliProcessor = new CliCommandProcessor(ruleRepo, contextProfileService, simulatorService, packageService, automationEngine);
            _ipcCts = new CancellationTokenSource();
            _ = Task.Run(() => cliProcessor.RunPipeServerLoopAsync(_ipcCts.Token));

            trayService.UpdateStates(
                monitorService.IsRunning,
                automationEngine.IsRunning,
                monitorService.IsGuestMode,
                automationEngine.IsPanicPaused,
                contextProfileService.ActiveProfile?.Name);

            StartBackgroundMaintenanceLoop(healthService, backupService, usageReportService, settingsService, logger);

            bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));
            if (!startMinimized)
            {
                ShowMainWindow();
            }

            await mainVm.InitializeAsync();

            if (!startMinimized && !settingsService.Current.HasCompletedOnboarding)
            {
                await OpenOnboardingWizardAsync();
            }
        }
        catch (Exception ex)
        {
            _logger?.Error("App.OnStartup", "Error crítico al inicializar la aplicación.", ex);
            System.Windows.MessageBox.Show(
                $"{LocalizationManager.Get("App_StartupError")}\n{ex.Message}",
                LocalizationManager.Get("App_StartupErrorTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            await ExitApplicationAsync();
        }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null) return;

        Dispatcher.Invoke(() =>
        {
            if (!_mainWindow.IsVisible)
            {
                _mainWindow.Show();
            }

            if (_mainWindow.WindowState == WindowState.Minimized)
            {
                _mainWindow.WindowState = WindowState.Normal;
            }

            _mainWindow.Activate();
            _mainWindow.Topmost = true;
            _mainWindow.Topmost = false;
            _mainWindow.Focus();
        });
    }

    private async Task ExitApplicationAsync()
    {
        if (_isExiting) return;
        _isExiting = true;

        try
        {
            _ipcCts?.Cancel();
            _ipcCts?.Dispose();
            _maintenanceCts?.Cancel();
            _maintenanceCts?.Dispose();
            _breakReminderService?.Dispose();

            if (_localApiService is not null)
            {
                await _localApiService.StopAsync();
                _localApiService.Dispose();
            }

            if (_automationEngine is not null)
            {
                await _automationEngine.StopAsync();
                _automationEngine.Dispose();
            }

            if (_monitorService is not null)
            {
                await _monitorService.StopAsync();
                _monitorService.Dispose();
            }

            _hotkeyService?.Dispose();
            _systemEventSource?.Stop();
            _systemEventSource?.Dispose();
            _windowEventSource?.Dispose();
            _trayIconService?.Dispose();
            _mainWindow?.ForceClose();
        }
        catch (Exception ex)
        {
            _logger?.Error("App.Exit", "Error durante el cierre ordenado.", ex);
        }
        finally
        {
            try
            {
                _singleInstanceMutex?.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
            _singleInstanceMutex?.Dispose();
            Shutdown();
        }
    }

    private static async Task<IReadOnlyList<CommandPaletteItem>> BuildCommandPaletteItemsAsync(
        MainViewModel mainVm,
        IRuleRepository ruleRepo,
        IContextProfileService contextProfileService,
        IAutomationEngine automationEngine,
        IAppHealthService healthService,
        IBackupService backupService,
        IUsageReportService usageReportService,
        ISettingsService settingsService)
    {
        var items = new List<CommandPaletteItem>();

        string navLbl = LocalizationManager.Get("CmdPal_CatNav");
        string cmdLbl = LocalizationManager.Get("CmdPal_CatCenter");
        string sysLbl = LocalizationManager.Get("CmdPal_CatSystem");
        string profLbl = LocalizationManager.Get("CmdPal_CatProfile");
        string ruleLbl = LocalizationManager.Get("CmdPal_CatRule");

        items.Add(new CommandPaletteItem { Id = "nav-dash", Category = CommandPaletteCategory.Navigation, CategoryLabel = navLbl, Title = LocalizationManager.Get("Nav_Dashboard"), Subtitle = LocalizationManager.Get("Dash_Subtitle"), ShortcutHint = "Ctrl+1", SearchKeywords = "dashboard inicio panel mando", ExecuteAsync = () => mainVm.NavigateAsync(nameof(AppSection.Dashboard)) });
        items.Add(new CommandPaletteItem { Id = "nav-act", Category = CommandPaletteCategory.Navigation, CategoryLabel = navLbl, Title = LocalizationManager.Get("Nav_Activity"), ShortcutHint = "Ctrl+2", SearchKeywords = "activity actividad ventanas tabs", ExecuteAsync = () => mainVm.NavigateAsync(nameof(AppSection.Activity)) });
        items.Add(new CommandPaletteItem { Id = "nav-stat", Category = CommandPaletteCategory.Navigation, CategoryLabel = navLbl, Title = LocalizationManager.Get("Nav_Statistics"), ShortcutHint = "Ctrl+3", SearchKeywords = "statistics estadisticas foco heatmap insights", ExecuteAsync = () => mainVm.NavigateAsync(nameof(AppSection.Statistics)) });
        items.Add(new CommandPaletteItem { Id = "nav-auto", Category = CommandPaletteCategory.Navigation, CategoryLabel = navLbl, Title = LocalizationManager.Get("Nav_Automations"), ShortcutHint = "Ctrl+4", SearchKeywords = "rules reglas automatizaciones", ExecuteAsync = () => mainVm.NavigateAsync(nameof(AppSection.Automations)) });
        items.Add(new CommandPaletteItem { Id = "nav-hist", Category = CommandPaletteCategory.Navigation, CategoryLabel = navLbl, Title = LocalizationManager.Get("Nav_History"), ShortcutHint = "Ctrl+5", SearchKeywords = "history historial logs", ExecuteAsync = () => mainVm.NavigateAsync(nameof(AppSection.History)) });
        items.Add(new CommandPaletteItem { Id = "nav-set", Category = CommandPaletteCategory.Navigation, CategoryLabel = navLbl, Title = LocalizationManager.Get("Nav_Settings"), ShortcutHint = "Ctrl+6", SearchKeywords = "settings ajustes configuracion salud", ExecuteAsync = () => mainVm.NavigateAsync(nameof(AppSection.Settings)) });

        items.Add(new CommandPaletteItem { Id = "sys-theme", Category = CommandPaletteCategory.System, CategoryLabel = sysLbl, Title = LocalizationManager.Get("CmdPal_ActTheme"), ShortcutHint = "Ctrl+T", SearchKeywords = "theme dark light claro oscuro", ExecuteAsync = mainVm.ToggleThemeAsync });
        items.Add(new CommandPaletteItem { Id = "sys-mon", Category = CommandPaletteCategory.System, CategoryLabel = sysLbl, Title = LocalizationManager.Get("CmdPal_ActMonitoring"), ShortcutHint = "Ctrl+M", SearchKeywords = "monitor seguimiento pausa", ExecuteAsync = mainVm.ToggleMonitoringAsync });
        items.Add(new CommandPaletteItem { Id = "sys-auto", Category = CommandPaletteCategory.System, CategoryLabel = sysLbl, Title = LocalizationManager.Get("CmdPal_ActAutomations"), ShortcutHint = "Ctrl+R", SearchKeywords = "automation rules engine reglas", ExecuteAsync = mainVm.ToggleAutomationAsync });
        items.Add(new CommandPaletteItem { Id = "sys-guest", Category = CommandPaletteCategory.System, CategoryLabel = sysLbl, Title = LocalizationManager.Get("CmdPal_ActGuest"), SearchKeywords = "guest invitado privacidad", ExecuteAsync = mainVm.ToggleGuestModeAsync });
        items.Add(new CommandPaletteItem { Id = "sys-power", Category = CommandPaletteCategory.System, CategoryLabel = sysLbl, Title = LocalizationManager.Get("CmdPal_ActPowerSaving"), SearchKeywords = "power ahorro bateria", ExecuteAsync = mainVm.TogglePowerSavingAsync });
        items.Add(new CommandPaletteItem { Id = "sys-panic", Category = CommandPaletteCategory.System, CategoryLabel = sysLbl, Title = LocalizationManager.Get("CmdPal_ActPanic"), SearchKeywords = "panic panico kill stop", ExecuteAsync = mainVm.TogglePanicAsync });
        if (mainVm.HasUndoAvailable)
        {
            items.Add(new CommandPaletteItem { Id = "sys-undo", Category = CommandPaletteCategory.System, CategoryLabel = sysLbl, Title = LocalizationManager.Get("Sidebar_UndoLast"), Subtitle = mainVm.LatestUndoDescription, SearchKeywords = "undo deshacer revert", ExecuteAsync = mainVm.UndoLatestAsync });
        }

        items.Add(new CommandPaletteItem
        {
            Id = "cmd-copy-report",
            Category = CommandPaletteCategory.CommandCenter,
            CategoryLabel = cmdLbl,
            Title = LocalizationManager.Get("CmdPal_ActCopyReport"),
            SearchKeywords = "report resumen copiar estadisticas",
            ExecuteAsync = () => mainVm.Statistics.CopyReportToClipboardAsync()
        });
        items.Add(new CommandPaletteItem
        {
            Id = "cmd-dispatch-daily",
            Category = CommandPaletteCategory.CommandCenter,
            CategoryLabel = cmdLbl,
            Title = LocalizationManager.Get("CmdPal_ActDispatchDaily"),
            SearchKeywords = "report informe diario enviar",
            ExecuteAsync = async () =>
            {
                var doc = await usageReportService.BuildReportAsync(DateTime.Today, DateTime.Today, "Daily");
                var s = settingsService.Current;
                await usageReportService.DispatchReportAsync(doc, s.AutoReportShowNotification, s.AutoReportSendWebhook, s.AutoReportSendEmail);
            }
        });
        items.Add(new CommandPaletteItem
        {
            Id = "cmd-compact-db",
            Category = CommandPaletteCategory.CommandCenter,
            CategoryLabel = cmdLbl,
            Title = LocalizationManager.Get("Set_HealthCompactBtn"),
            SearchKeywords = "compactar sqlite database mantenimiento",
            ExecuteAsync = async () => await healthService.CompactDatabaseAsync()
        });
        items.Add(new CommandPaletteItem
        {
            Id = "cmd-backup-now",
            Category = CommandPaletteCategory.CommandCenter,
            CategoryLabel = cmdLbl,
            Title = LocalizationManager.Get("Set_CreateBackupBtn"),
            SearchKeywords = "backup copia seguridad",
            ExecuteAsync = async () => await backupService.CreateBackupAsync(includeHistory: settingsService.Current.IncludeHistoryInBackup)
        });

        var profiles = await contextProfileService.GetAllAsync();
        foreach (var p in profiles.Where(x => x.IsEnabled))
        {
            var profile = p;
            items.Add(new CommandPaletteItem
            {
                Id = $"prof-{profile.Id}",
                Category = CommandPaletteCategory.Profile,
                CategoryLabel = profLbl,
                Title = LocalizationManager.Format("CmdPal_ProfileActivateFormat", profile.Name),
                Subtitle = profile.Description,
                SearchKeywords = $"profile modo contexto {profile.Name}",
                ExecuteAsync = () => contextProfileService.SetActiveProfileAsync(profile.Id, isAutomatic: false, reason: "Paleta de comandos (Ctrl+K)")
            });
        }

        var rules = await ruleRepo.GetAllAsync();
        foreach (var r in rules.Take(40))
        {
            var rule = r;
            items.Add(new CommandPaletteItem
            {
                Id = $"rule-{rule.Id}",
                Category = CommandPaletteCategory.Rule,
                CategoryLabel = ruleLbl,
                Title = LocalizationManager.Format("CmdPal_RuleRunFormat", rule.Name),
                Subtitle = rule.Trigger.Summary,
                SearchKeywords = $"rule regla ejecutar {rule.Name} {rule.Description}",
                ExecuteAsync = () => automationEngine.ExecuteRuleManuallyAsync(rule.Id)
            });
        }

        return items;
    }

    private void StartBackgroundMaintenanceLoop(
        IAppHealthService healthService,
        IBackupService backupService,
        IUsageReportService usageReportService,
        ISettingsService settingsService,
        IAppLogger logger)
    {
        _maintenanceCts = new CancellationTokenSource();
        var ct = _maintenanceCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(45), ct).ConfigureAwait(false);
                DateTime lastArchiveUtc = DateTime.MinValue;

                using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
                do
                {
                    if (ct.IsCancellationRequested) break;

                    try
                    {
                        await usageReportService.CheckAndDispatchScheduledReportsAsync(DateTime.Now, ct).ConfigureAwait(false);
                        await backupService.RunScheduledBackupIfDueAsync(ct).ConfigureAwait(false);

                        var current = settingsService.Current;
                        if (current.AutoSyncEnabled && !string.IsNullOrWhiteSpace(current.SyncFolderPath))
                        {
                            await backupService.SyncWithFolderAsync(current.SyncFolderPath, ct).ConfigureAwait(false);
                        }

                        if ((DateTime.UtcNow - lastArchiveUtc) >= TimeSpan.FromHours(24))
                        {
                            lastArchiveUtc = DateTime.UtcNow;
                            await healthService.ArchiveOldHistoryAsync(ct).ConfigureAwait(false);
                            healthService.CleanOldLogsAsync(retentionDays: 14);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.Warning("App.Maintenance", $"Error en tarea de mantenimiento en segundo plano: {ex.Message}");
                    }
                }
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
            }
        }, ct);
    }
}
