using System.Collections.Concurrent;
using System.Diagnostics;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.Core.Automation;

public sealed class AutomationEngine : IAutomationEngine
{
    private readonly IRuleRepository _ruleRepository;
    private readonly IExecutionLogRepository _logRepository;
    private readonly IActivityMonitorService _monitorService;
    private readonly IWindowDetector _windowDetector;
    private readonly IIdleDetector _idleDetector;
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private readonly ConditionEvaluator _conditionEvaluator;
    private readonly ActionExecutor _actionExecutor;
    private readonly IAppLogger _logger;
    private readonly IActivityRepository? _activityRepository;
    private readonly IVariableService? _variableService;
    private readonly IUndoService? _undoService;
    private readonly ISystemEventSource? _systemEventSource;
    private readonly IContextProfileService? _contextProfileService;
    private readonly IPowerStatusProvider? _powerStatusProvider;

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _rulesCacheLock = new(1, 1);
    private readonly ConcurrentDictionary<Guid, byte> _executingRules = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _windowLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, int> _lastContinuousMinuteFired = new();
    private readonly ConcurrentDictionary<Guid, int> _lastIdleMinuteFired = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _lastIntervalTriggerUtc = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _lastDailyActiveFiredDate = new();
    private readonly ConcurrentDictionary<Guid, bool> _batteryLowFiredState = new();

    private List<AutomationRule> _rulesCache = new();
    private ForegroundWindowInfo? _lastObservedWindow;
    private SystemPowerState? _latestPowerState;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource _panicCts = new();
    private Task? _schedulerTask;
    private bool _startupTriggersEvaluated;
    private volatile bool _isPanicPaused;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public bool IsPanicPaused => _isPanicPaused;

    public event EventHandler<bool>? EngineStateChanged;
    public event EventHandler<bool>? PanicStateChanged;
    public event EventHandler<RuleExecutionLog>? RuleExecuted;

    public AutomationEngine(
        IRuleRepository ruleRepository,
        IExecutionLogRepository logRepository,
        IActivityMonitorService monitorService,
        IWindowDetector windowDetector,
        IIdleDetector idleDetector,
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        ConditionEvaluator conditionEvaluator,
        ActionExecutor actionExecutor,
        IAppLogger logger,
        IActivityRepository? activityRepository = null,
        IVariableService? variableService = null,
        IUndoService? undoService = null,
        ISystemEventSource? systemEventSource = null,
        IContextProfileService? contextProfileService = null,
        IPowerStatusProvider? powerStatusProvider = null)
    {
        _ruleRepository = ruleRepository;
        _logRepository = logRepository;
        _monitorService = monitorService;
        _windowDetector = windowDetector;
        _idleDetector = idleDetector;
        _settingsService = settingsService;
        _securityGuard = securityGuard;
        _conditionEvaluator = conditionEvaluator;
        _actionExecutor = actionExecutor;
        _logger = logger;
        _activityRepository = activityRepository;
        _variableService = variableService;
        _undoService = undoService;
        _systemEventSource = systemEventSource;
        _contextProfileService = contextProfileService;
        _powerStatusProvider = powerStatusProvider ?? (windowDetector as IPowerStatusProvider);
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        await _lifecycleLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (IsRunning)
            {
                return;
            }

            if (_variableService is not null)
            {
                await _variableService.InitializeAsync(ct).ConfigureAwait(false);
            }

            if (_contextProfileService is not null)
            {
                await _contextProfileService.InitializeAsync(ct).ConfigureAwait(false);
            }

            await ReloadRulesAsync(ct).ConfigureAwait(false);

            _monitorService.ForegroundApplicationChanged += OnForegroundApplicationChanged;
            _monitorService.WindowTitleChanged += OnWindowTitleChanged;
            _monitorService.ProcessLifecycleChanged += OnProcessLifecycleChanged;
            _monitorService.IdleStateChanged += OnIdleStateChanged;
            _monitorService.ContinuousActivityTick += OnContinuousActivityTick;

            if (_systemEventSource is not null)
            {
                _systemEventSource.WifiChanged += OnWifiChanged;
                _systemEventSource.PowerChanged += OnPowerChanged;
                _systemEventSource.ExternalMonitorChanged += OnExternalMonitorChanged;
                _systemEventSource.AudioDeviceChanged += OnAudioDeviceChanged;
                _systemEventSource.SessionLockChanged += OnSessionLockChanged;
                _systemEventSource.UsbDriveChanged += OnUsbDriveChanged;
                _systemEventSource.WatchedFileCreated += OnWatchedFileCreated;
                _systemEventSource.ClipboardChanged += OnClipboardChanged;
                _systemEventSource.MediaUsageChanged += OnMediaUsageChanged;
            }

            if (_contextProfileService is not null)
            {
                _contextProfileService.ActiveProfileChanged += OnContextProfileChanged;
            }

            _cts = new CancellationTokenSource();
            IsRunning = true;
            _schedulerTask = Task.Run(() => SchedulerLoopAsync(_cts.Token));

            EngineStateChanged?.Invoke(this, true);
            _logger.Info(nameof(AutomationEngine), "Motor de automatización iniciado.");

            if (!_startupTriggersEvaluated)
            {
                _startupTriggersEvaluated = true;
                _ = Task.Run(() => EvaluateSystemStartupTriggersAsync(_cts.Token));
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!IsRunning)
            {
                return;
            }

            IsRunning = false;
            _monitorService.ForegroundApplicationChanged -= OnForegroundApplicationChanged;
            _monitorService.WindowTitleChanged -= OnWindowTitleChanged;
            _monitorService.ProcessLifecycleChanged -= OnProcessLifecycleChanged;
            _monitorService.IdleStateChanged -= OnIdleStateChanged;
            _monitorService.ContinuousActivityTick -= OnContinuousActivityTick;

            if (_systemEventSource is not null)
            {
                _systemEventSource.WifiChanged -= OnWifiChanged;
                _systemEventSource.PowerChanged -= OnPowerChanged;
                _systemEventSource.ExternalMonitorChanged -= OnExternalMonitorChanged;
                _systemEventSource.AudioDeviceChanged -= OnAudioDeviceChanged;
                _systemEventSource.SessionLockChanged -= OnSessionLockChanged;
                _systemEventSource.UsbDriveChanged -= OnUsbDriveChanged;
                _systemEventSource.WatchedFileCreated -= OnWatchedFileCreated;
                _systemEventSource.ClipboardChanged -= OnClipboardChanged;
                _systemEventSource.MediaUsageChanged -= OnMediaUsageChanged;
            }

            if (_contextProfileService is not null)
            {
                _contextProfileService.ActiveProfileChanged -= OnContextProfileChanged;
            }

            _cts?.Cancel();
            if (_schedulerTask is not null)
            {
                try
                {
                    await _schedulerTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            _cts?.Dispose();
            _cts = null;
            _schedulerTask = null;

            EngineStateChanged?.Invoke(this, false);
            _logger.Info(nameof(AutomationEngine), "Motor de automatización detenido.");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public Task TriggerPanicPauseAsync()
    {
        if (!_isPanicPaused)
        {
            _isPanicPaused = true;
            try
            {
                _panicCts.Cancel();
            }
            catch
            {
            }

            _logger.Warning(nameof(AutomationEngine), "BOTÓN DE PÁNICO ACTIVADO: toda automatización detenida al instante.");
            PanicStateChanged?.Invoke(this, true);
        }

        return Task.CompletedTask;
    }

    public Task ResumeFromPanicAsync()
    {
        if (_isPanicPaused)
        {
            var oldCts = _panicCts;
            _panicCts = new CancellationTokenSource();
            try { oldCts.Dispose(); } catch { }

            _isPanicPaused = false;
            _logger.Info(nameof(AutomationEngine), "Modo pánico desactivado: automatización reanudada.");
            PanicStateChanged?.Invoke(this, false);
        }

        return Task.CompletedTask;
    }

    public async Task ReloadRulesAsync(CancellationToken ct = default)
    {
        var rules = await _ruleRepository.GetAllAsync(ct).ConfigureAwait(false);
        var nowLocal = DateTime.Now;
        foreach (var rule in rules)
        {
            if (rule.Trigger.Type == TriggerType.Schedule && rule.IsEnabled)
            {
                rule.NextScheduledExecutionUtc = ScheduleHelper.CalculateNextExecutionUtc(rule.Trigger, nowLocal);
            }
            else if (rule.Trigger.Type == TriggerType.Schedule && !rule.IsEnabled)
            {
                rule.NextScheduledExecutionUtc = null;
            }
        }

        await _rulesCacheLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _rulesCache = rules
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        finally
        {
            _rulesCacheLock.Release();
        }

        if (_systemEventSource is not null)
        {
            var enabled = rules.Where(r => r.IsEnabled).ToList();
            var folders = enabled
                .Where(r => r.Trigger.Type == TriggerType.WatchedFolderFileCreated && !string.IsNullOrWhiteSpace(r.Trigger.WatchedFolderPath))
                .Select(r => r.Trigger.WatchedFolderPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            bool watchClipboard = enabled.Any(r => r.Trigger.Type == TriggerType.ClipboardChanged);
            bool watchMedia = enabled.Any(r => r.Trigger.Type == TriggerType.CameraOrMicActiveChanged ||
                                              r.Conditions.Any(c => c.Type == ConditionType.CameraOrMicActive));

            if (!watchMedia && _contextProfileService is not null)
            {
                var profiles = await _contextProfileService.GetAllAsync(ct).ConfigureAwait(false);
                watchMedia = profiles.Any(p => p.IsEnabled && p.AutoMatchCameraOrMicActive);
            }

            _systemEventSource.UpdateWatches(folders, watchClipboard, watchMedia);
        }
    }

    public async Task<RuleExecutionLog> ExecuteRuleManuallyAsync(Guid ruleId, CancellationToken ct = default)
    {
        var rule = await _ruleRepository.GetByIdAsync(ruleId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("La regla solicitada no existe.");

        var context = await BuildCurrentContextAsync("Prueba manual", isManualTest: true, ct: ct).ConfigureAwait(false);
        if (_isPanicPaused)
        {
            return await RecordLogAsync(
                rule,
                context,
                "Botón de pánico activo",
                "La automatización está pausada por modo pánico.",
                ExecutionStatus.Blocked,
                "Pausa de emergencia activa.",
                0,
                null,
                null,
                null,
                ct).ConfigureAwait(false);
        }

        return await ExecuteRuleInternalAsync(rule, context, ct).ConfigureAwait(false);
    }

    public async Task<int> TriggerPluginEventAsync(
        string pluginId,
        string componentId,
        Dictionary<string, string>? eventData = null,
        CancellationToken ct = default)
    {
        if (!IsRunning || _isPanicPaused || string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(componentId))
        {
            return 0;
        }

        var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
        int matched = 0;

        foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.PluginEvent))
        {
            if (_isPanicPaused) break;
            if (!string.Equals(rule.Trigger.PluginId.Trim(), pluginId.Trim(), StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(rule.Trigger.PluginComponentId.Trim(), componentId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            matched++;
            var ctx = await BuildCurrentContextAsync($"Plugin {pluginId}:{componentId}", ct: ct).ConfigureAwait(false);
            if (eventData is not null)
            {
                foreach (var kv in eventData)
                {
                    ctx.LastOutputs[$"plugin.{kv.Key}"] = kv.Value;
                }
            }

            await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? ct)).ConfigureAwait(false);
        }

        return matched;
    }

    private async Task<RuleExecutionLog> ExecuteChainedRuleAsync(Guid targetRuleId, AutomationContext inheritedContext, CancellationToken ct)
    {
        var rule = await _ruleRepository.GetByIdAsync(targetRuleId, ct).ConfigureAwait(false);
        if (rule is null)
        {
            return new RuleExecutionLog
            {
                RuleId = targetRuleId,
                RuleName = targetRuleId.ToString(),
                TriggerSource = inheritedContext.TriggerSource,
                Status = ExecutionStatus.Failed,
                ErrorMessage = "Regla encadenada no encontrada."
            };
        }

        if (!rule.IsEnabled)
        {
            return await RecordLogAsync(
                rule,
                inheritedContext,
                "Regla deshabilitada",
                "Regla encadenada omitida porque está deshabilitada.",
                ExecutionStatus.Skipped,
                null,
                0,
                null,
                null,
                null,
                ct).ConfigureAwait(false);
        }

        return await ExecuteRuleInternalAsync(rule, inheritedContext, ct).ConfigureAwait(false);
    }

    private async Task SchedulerLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            if (_isPanicPaused)
            {
                continue;
            }

            try
            {
                if (_variableService is not null)
                {
                    await _variableService.EnsureDailyRolloverAsync(ct).ConfigureAwait(false);
                }

                var nowLocal = DateTime.Now;
                var nowUtc = DateTime.UtcNow;
                var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);

                // 1. Evaluate Schedule triggers
                foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.Schedule))
                {
                    if (_isPanicPaused) break;
                    if (ScheduleHelper.ShouldFireThisMinute(rule.Trigger, nowLocal, rule.LastExecutedUtc))
                    {
                        var ctx = await BuildCurrentContextAsync($"Horario ({nowLocal:HH:mm})", ct: ct).ConfigureAwait(false);
                        _ = Task.Run(() => ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(ct)), ct);
                    }
                }

                // 2. Evaluate IdleTimeReached triggers
                var idleDuration = _idleDetector.GetIdleDuration();
                int currentIdleMinute = (int)Math.Floor(idleDuration.TotalMinutes);
                foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.IdleTimeReached))
                {
                    if (_isPanicPaused) break;
                    if (currentIdleMinute >= rule.Trigger.ThresholdMinutes)
                    {
                        if (!_lastIdleMinuteFired.TryGetValue(rule.Id, out int firedAt) || firedAt > currentIdleMinute)
                        {
                            _lastIdleMinuteFired[rule.Id] = currentIdleMinute;
                            var ctx = await BuildCurrentContextAsync($"Inactividad ({currentIdleMinute} min)", ct: ct).ConfigureAwait(false);
                            _ = Task.Run(() => ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(ct)), ct);
                        }
                    }
                    else
                    {
                        _lastIdleMinuteFired.TryRemove(rule.Id, out _);
                    }
                }

                // 3. Evaluate PeriodicInterval triggers
                foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.PeriodicInterval))
                {
                    if (_isPanicPaused) break;
                    int intervalMins = Math.Max(1, rule.Trigger.IntervalMinutes);
                    var last = _lastIntervalTriggerUtc.GetOrAdd(rule.Id, nowUtc);
                    if (nowUtc - last >= TimeSpan.FromMinutes(intervalMins))
                    {
                        _lastIntervalTriggerUtc[rule.Id] = nowUtc;
                        var ctx = await BuildCurrentContextAsync($"Intervalo cada {intervalMins} min", ct: ct).ConfigureAwait(false);
                        _ = Task.Run(() => ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(ct)), ct);
                    }
                }

                // 4. Evaluate DailyActiveReached triggers
                var dailyRules = rules.Where(r => r.Trigger.Type == TriggerType.DailyActiveReached).ToList();
                if (dailyRules.Count > 0 && !_isPanicPaused)
                {
                    var dailyDuration = await GetDailyActiveDurationAsync(ct).ConfigureAwait(false);
                    int dailyMinutes = (int)Math.Floor(dailyDuration.TotalMinutes);
                    foreach (var rule in dailyRules)
                    {
                        if (dailyMinutes >= rule.Trigger.ThresholdMinutes &&
                            (!_lastDailyActiveFiredDate.TryGetValue(rule.Id, out var firedDate) || firedDate != nowLocal.Date))
                        {
                            _lastDailyActiveFiredDate[rule.Id] = nowLocal.Date;
                            var ctx = await BuildCurrentContextAsync($"Actividad diaria ({dailyMinutes} min)", ct: ct).ConfigureAwait(false);
                            _ = Task.Run(() => ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(ct)), ct);
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Error(nameof(AutomationEngine), "Error en bucle de programación de reglas.", ex);
            }
        }
    }

    private async Task EvaluateSystemStartupTriggersAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3), ct).ConfigureAwait(false);
            if (_isPanicPaused) return;
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.SystemStartup))
            {
                if (_isPanicPaused) break;
                var ctx = await BuildCurrentContextAsync("Inicio del sistema", ct: ct).ConfigureAwait(false);
                await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(ct)).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(AutomationEngine), "Error evaluando disparadores de inicio del sistema.", ex);
        }
    }

    private void OnForegroundApplicationChanged(object? sender, ForegroundWindowInfo fg)
    {
        if (!IsRunning || _isPanicPaused) return;

        _ = Task.Run(async () =>
        {
            await EvaluateProfileAutoSwitchAsync().ConfigureAwait(false);
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.ApplicationFocused))
            {
                if (_isPanicPaused) break;
                if (MatchesTriggerWindow(rule.Trigger, fg))
                {
                    var ctx = await BuildCurrentContextAsync(
                        $"Ventana enfocada: {fg.ProcessName} · {fg.ResolvedTabUniqueId}",
                        triggerWindow: fg).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnWindowTitleChanged(object? sender, ForegroundWindowInfo fg)
    {
        if (!IsRunning || _isPanicPaused) return;

        var previous = _lastObservedWindow;
        _lastObservedWindow = fg;

        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);

            foreach (var rule in rules.Where(r => r.Trigger.Type is TriggerType.TabFocused or TriggerType.WindowTitleChanged))
            {
                if (_isPanicPaused) break;
                bool hasFilter = !string.IsNullOrWhiteSpace(rule.Trigger.TargetProcessName) ||
                                 !string.IsNullOrWhiteSpace(rule.Trigger.TargetWindowTitle) ||
                                 !string.IsNullOrWhiteSpace(rule.Trigger.TargetTabId);

                bool matched = rule.Trigger.Type == TriggerType.WindowTitleChanged && !hasFilter
                    ? true
                    : MatchesTriggerWindow(rule.Trigger, fg);

                if (matched)
                {
                    var source = string.IsNullOrWhiteSpace(fg.WindowTitle)
                        ? $"Pestaña enfocada: {fg.ProcessName} [{fg.ResolvedTabUniqueId}]"
                        : $"Pestaña enfocada: {fg.WindowTitle} [{fg.ResolvedTabUniqueId}]";
                    var ctx = await BuildCurrentContextAsync(source, triggerWindow: fg).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }

            if (previous is not null && !_isPanicPaused)
            {
                foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.WindowTitleClosed))
                {
                    if (_isPanicPaused) break;
                    if (MatchesTriggerWindow(rule.Trigger, previous) && !MatchesTriggerWindow(rule.Trigger, fg))
                    {
                        var ctx = await BuildCurrentContextAsync(
                            $"Salida de pestaña: {previous.WindowTitle} [{previous.ResolvedTabUniqueId}]",
                            triggerWindow: previous).ConfigureAwait(false);
                        await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                    }
                }
            }
        });
    }

    private static bool MatchesTriggerWindow(TriggerConfig trigger, ForegroundWindowInfo window)
    {
        if (!string.IsNullOrWhiteSpace(trigger.TargetWindowTitle) || !string.IsNullOrWhiteSpace(trigger.TargetTabId))
        {
            return TextMatchHelper.MatchesWindowFilter(
                window.ProcessName,
                window.WindowTitle,
                window.ResolvedTabUniqueId,
                trigger.TargetProcessName,
                trigger.TargetWindowTitle,
                trigger.TargetTabId,
                trigger.TitleMatchMode);
        }

        if (string.IsNullOrWhiteSpace(trigger.TargetProcessName))
        {
            return false;
        }

        var target = SecurityGuard.NormalizeProcessName(trigger.TargetProcessName);
        return string.Equals(window.ProcessName, target, StringComparison.OrdinalIgnoreCase);
    }

    private void OnProcessLifecycleChanged(object? sender, ProcessLifecycleEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;

        _ = Task.Run(async () =>
        {
            await EvaluateProfileAutoSwitchAsync().ConfigureAwait(false);
            var expectedType = e.IsStarted ? TriggerType.ApplicationStarted : TriggerType.ApplicationClosed;
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);

            foreach (var rule in rules.Where(r => r.Trigger.Type == expectedType))
            {
                if (_isPanicPaused) break;
                var target = SecurityGuard.NormalizeProcessName(rule.Trigger.TargetProcessName);
                if (string.Equals(e.ProcessName, target, StringComparison.OrdinalIgnoreCase))
                {
                    var label = e.IsStarted ? $"Inicio de app: {e.ProcessName}" : $"Cierre de app: {e.ProcessName}";
                    var ctx = await BuildCurrentContextAsync(label, triggerProcessName: e.ProcessName).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnIdleStateChanged(object? sender, IdleTransitionEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;

        if (!e.IsNowIdle)
        {
            _lastIdleMinuteFired.Clear();

            _ = Task.Run(async () =>
            {
                var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
                foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.ActivityResumed))
                {
                    if (_isPanicPaused) break;
                    if (e.PreviousIdleDuration.TotalMinutes >= rule.Trigger.MinimumIdleMinutesForResume)
                    {
                        var ctx = await BuildCurrentContextAsync($"Regreso tras {(int)e.PreviousIdleDuration.TotalMinutes} min inactivo").ConfigureAwait(false);
                        await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                    }
                }
            });
        }
        else
        {
            _lastContinuousMinuteFired.Clear();
        }
    }

    private void OnContinuousActivityTick(object? sender, TimeSpan continuousDuration)
    {
        if (!IsRunning || _isPanicPaused) return;

        int currentMinutes = (int)Math.Floor(continuousDuration.TotalMinutes);
        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.ContinuousActivityReached))
            {
                if (_isPanicPaused) break;
                if (currentMinutes >= rule.Trigger.ThresholdMinutes && rule.Trigger.ThresholdMinutes > 0)
                {
                    if (!_lastContinuousMinuteFired.TryGetValue(rule.Id, out int lastMin) || currentMinutes - lastMin >= rule.Trigger.ThresholdMinutes)
                    {
                        _lastContinuousMinuteFired[rule.Id] = currentMinutes;
                        var ctx = await BuildCurrentContextAsync($"Actividad continua ({currentMinutes} min)").ConfigureAwait(false);
                        await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                    }
                }
            }
        });
    }

    private void OnWifiChanged(object? sender, WifiStateChangedEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;
        _ = Task.Run(async () =>
        {
            await EvaluateProfileAutoSwitchAsync().ConfigureAwait(false);
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.WifiChanged))
            {
                if (_isPanicPaused) break;
                bool matched = rule.Trigger.WifiMode switch
                {
                    WifiTriggerMode.Connected => e.IsConnected,
                    WifiTriggerMode.Disconnected => !e.IsConnected,
                    WifiTriggerMode.SpecificSsid => e.IsConnected &&
                        !string.IsNullOrWhiteSpace(e.Ssid) &&
                        rule.Trigger.TargetWifiSsid.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Any(s => string.Equals(s, e.Ssid.Trim(), StringComparison.OrdinalIgnoreCase)),
                    _ => true
                };

                if (matched)
                {
                    var src = e.IsConnected ? $"Wi-Fi conectado: {e.Ssid}" : "Wi-Fi desconectado";
                    var ctx = await BuildCurrentContextAsync(src).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnPowerChanged(object? sender, SystemPowerState state)
    {
        _latestPowerState = state;
        if (!IsRunning || _isPanicPaused) return;

        _ = Task.Run(async () =>
        {
            await EvaluateProfileAutoSwitchAsync().ConfigureAwait(false);
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.BatteryLowOrPowerChanged))
            {
                if (_isPanicPaused) break;
                bool matched;
                if (rule.Trigger.RequirePluggedIn)
                {
                    matched = !state.IsOnBattery;
                    if (!matched) _batteryLowFiredState.TryRemove(rule.Id, out _);
                }
                else
                {
                    bool isLow = state.IsOnBattery && state.BatteryPercent >= 0 && state.BatteryPercent <= Math.Clamp(rule.Trigger.BatteryPercentThreshold, 5, 95);
                    if (isLow)
                    {
                        matched = _batteryLowFiredState.TryAdd(rule.Id, true);
                    }
                    else
                    {
                        _batteryLowFiredState.TryRemove(rule.Id, out _);
                        matched = false;
                    }
                }

                if (matched)
                {
                    var src = state.IsOnBattery ? $"Batería baja ({state.BatteryPercent}%)" : "Equipo enchufado (CA)";
                    var ctx = await BuildCurrentContextAsync(src).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnExternalMonitorChanged(object? sender, MonitorChangedEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;
        _ = Task.Run(async () =>
        {
            await EvaluateProfileAutoSwitchAsync().ConfigureAwait(false);
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.ExternalMonitorChanged))
            {
                if (_isPanicPaused) break;
                bool hasExt = e.MonitorCount > 1;
                if (rule.Trigger.RequireExternalMonitorConnected == hasExt)
                {
                    var src = hasExt ? $"Monitor externo conectado (total {e.MonitorCount})" : "Monitor externo desconectado";
                    var ctx = await BuildCurrentContextAsync(src).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnAudioDeviceChanged(object? sender, AudioDeviceChangedEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;
        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.AudioDeviceChanged))
            {
                if (_isPanicPaused) break;
                bool matched = rule.Trigger.AudioMode switch
                {
                    AudioTriggerMode.Connected => e.IsConnected,
                    AudioTriggerMode.Disconnected => !e.IsConnected,
                    _ => true
                };

                if (matched)
                {
                    var src = e.IsConnected ? $"Audio conectado ({e.OutputDeviceCount})" : $"Audio desconectado ({e.OutputDeviceCount})";
                    var ctx = await BuildCurrentContextAsync(src).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnSessionLockChanged(object? sender, SessionSwitchEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;
        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.SessionLockChanged))
            {
                if (_isPanicPaused) break;
                if (rule.Trigger.SessionLocked == e.IsLocked)
                {
                    var ctx = await BuildCurrentContextAsync(e.IsLocked ? "Sesión bloqueada" : "Sesión desbloqueada").ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnUsbDriveChanged(object? sender, UsbDriveEventArgs e)
    {
        if (!IsRunning || _isPanicPaused || !e.IsInserted) return;
        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.UsbDriveInserted))
            {
                if (_isPanicPaused) break;
                var ctx = await BuildCurrentContextAsync($"USB insertado: {e.DriveLetter}", triggerDriveLetter: e.DriveLetter).ConfigureAwait(false);
                await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
            }
        });
    }

    private void OnWatchedFileCreated(object? sender, WatchedFileEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;
        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.WatchedFolderFileCreated))
            {
                if (_isPanicPaused) break;
                if (!string.Equals(rule.Trigger.WatchedFolderPath.Trim().TrimEnd('\\'), e.FolderPath.Trim().TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var extFilter = string.IsNullOrWhiteSpace(rule.Trigger.WatchedFileExtension) ? "*" : rule.Trigger.WatchedFileExtension.Trim();
                bool extOk = extFilter == "*" || string.Equals(System.IO.Path.GetExtension(e.FilePath), extFilter.StartsWith('.') ? extFilter : "." + extFilter, StringComparison.OrdinalIgnoreCase);
                if (extOk)
                {
                    var ctx = await BuildCurrentContextAsync($"Archivo nuevo: {System.IO.Path.GetFileName(e.FilePath)}", triggerFilePath: e.FilePath).ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnClipboardChanged(object? sender, string previewText)
    {
        if (!IsRunning || _isPanicPaused) return;
        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.ClipboardChanged))
            {
                if (_isPanicPaused) break;
                var ctx = await BuildCurrentContextAsync("Cambio de portapapeles", clipboardPreview: previewText).ConfigureAwait(false);
                await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
            }
        });
    }

    private void OnMediaUsageChanged(object? sender, MediaDeviceStateChangedEventArgs e)
    {
        if (!IsRunning || _isPanicPaused) return;
        _ = Task.Run(async () =>
        {
            await EvaluateProfileAutoSwitchAsync().ConfigureAwait(false);
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.CameraOrMicActiveChanged))
            {
                if (_isPanicPaused) break;
                bool kindMatch = rule.Trigger.MediaKind == MediaDeviceKind.Any || rule.Trigger.MediaKind == e.Kind;
                if (kindMatch && rule.Trigger.MediaExpectActive == e.IsActive)
                {
                    var ctx = await BuildCurrentContextAsync($"{e.Kind}: {(e.IsActive ? "Activo" : "Inactivo")}").ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private void OnContextProfileChanged(object? sender, ContextProfileChangedEventArgs e)
    {
        if (!IsRunning || _isPanicPaused || e.CurrentProfile is null) return;
        _ = Task.Run(async () =>
        {
            var rules = await GetEnabledRulesSnapshotAsync().ConfigureAwait(false);
            foreach (var rule in rules.Where(r => r.Trigger.Type == TriggerType.ContextProfileChanged))
            {
                if (_isPanicPaused) break;
                bool idMatch = !rule.Trigger.TargetContextProfileId.HasValue || rule.Trigger.TargetContextProfileId == Guid.Empty
                    ? (string.IsNullOrWhiteSpace(rule.Trigger.TargetContextProfileName) ||
                       string.Equals(rule.Trigger.TargetContextProfileName.Trim(), e.CurrentProfile.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                    : rule.Trigger.TargetContextProfileId == e.CurrentProfile.Id;

                if (idMatch)
                {
                    var ctx = await BuildCurrentContextAsync($"Perfil: {e.CurrentProfile.Name}").ConfigureAwait(false);
                    await ExecuteRuleInternalAsync(rule, ctx, GetLinkedRunToken(_cts?.Token ?? CancellationToken.None)).ConfigureAwait(false);
                }
            }
        });
    }

    private async Task EvaluateProfileAutoSwitchAsync()
    {
        if (_contextProfileService is null) return;
        try
        {
            var snap = _systemEventSource?.GetCurrentSnapshot();
            var power = _latestPowerState ?? _powerStatusProvider?.GetPowerState();
            await _contextProfileService.EvaluateAutoSwitchAsync(
                snap?.WifiSsid,
                _windowDetector.GetRunningProcessNames(),
                power?.IsOnBattery ?? _monitorService.IsOnBattery,
                snap?.MonitorCount ?? 1,
                (snap?.IsCameraActive ?? false) || (snap?.IsMicrophoneActive ?? false),
                DateTime.Now).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(AutomationEngine), $"Error evaluando perfil automático: {ex.Message}");
        }
    }

    private CancellationToken GetLinkedRunToken(CancellationToken baseCt)
    {
        try
        {
            return CancellationTokenSource.CreateLinkedTokenSource(baseCt, _panicCts.Token).Token;
        }
        catch
        {
            return _panicCts.Token;
        }
    }

    private async Task<RuleExecutionLog> ExecuteRuleInternalAsync(AutomationRule rule, AutomationContext context, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        context.CurrentRuleId = rule.Id;

        if (_isPanicPaused)
        {
            return await RecordLogAsync(rule, context, "Botón de pánico activo", "Automatización pausada al instante.", ExecutionStatus.Blocked, "Modo pánico activo.", sw.ElapsedMilliseconds, null, null, null, ct).ConfigureAwait(false);
        }

        if (context.VisitedRuleIds.Contains(rule.Id) ||
            context.RecursionDepth >= _settingsService.Current.MaxAutomationRecursionDepth)
        {
            return await RecordLogAsync(rule, context, "Protección recursiva", "Ejecución bloqueada para evitar bucle recursivo.", ExecutionStatus.Blocked, "Límite de recursión alcanzado.", sw.ElapsedMilliseconds, null, null, null, ct).ConfigureAwait(false);
        }

        if (!_executingRules.TryAdd(rule.Id, 0))
        {
            return await RecordLogAsync(rule, context, "Ejecución simultánea", "Regla omitida porque ya se encuentra en ejecución.", ExecutionStatus.Skipped, null, sw.ElapsedMilliseconds, null, null, null, ct).ConfigureAwait(false);
        }

        try
        {
            if (_variableService is not null)
            {
                await _variableService.EnsureDailyRolloverAsync(ct).ConfigureAwait(false);
            }

            if (!context.IsManualTest &&
                !rule.IgnoreQuietHours &&
                SecurityGuard.IsInQuietHours(_settingsService.Current, context.NowLocal))
            {
                return await RecordLogAsync(rule, context, "Horas de silencio", $"Regla omitida ({_settingsService.Current.QuietHoursStart}-{_settingsService.Current.QuietHoursEnd}).", ExecutionStatus.Skipped, null, sw.ElapsedMilliseconds, null, null, null, ct).ConfigureAwait(false);
            }

            if (!context.IsManualTest &&
                _securityGuard.IsCooldownActive(rule.Id, rule.CooldownSeconds, context.NowUtc, out var remaining))
            {
                return await RecordLogAsync(rule, context, "Cooldown activo", $"Regla omitida (espera restante: {remaining.TotalSeconds:F0}s).", ExecutionStatus.Skipped, null, sw.ElapsedMilliseconds, null, null, null, ct).ConfigureAwait(false);
            }

            if (!_conditionEvaluator.EvaluateAllWithTrace(rule, context, out var failedCondition, out var conditionTrace))
            {
                return await RecordLogAsync(rule, context, "Evaluación de condiciones", failedCondition ?? "Condiciones no cumplidas.", ExecutionStatus.Skipped, null, sw.ElapsedMilliseconds, null, conditionTrace, null, ct).ConfigureAwait(false);
            }

            if (!context.IsManualTest &&
                !rule.BypassGlobalRateLimit &&
                !_securityGuard.TryAcquireRuleExecutionSlot(_settingsService.Current.MaxRuleExecutionsPerMinute, context.NowUtc))
            {
                return await RecordLogAsync(rule, context, "Límite global por minuto", $"Máximo global ({_settingsService.Current.MaxRuleExecutionsPerMinute}/min) alcanzado.", ExecutionStatus.Skipped, null, sw.ElapsedMilliseconds, null, conditionTrace, null, ct).ConfigureAwait(false);
            }

            _securityGuard.MarkRuleTriggered(rule.Id, context.NowUtc);
            context.VisitedRuleIds.Add(rule.Id);

            var traceSteps = new List<ExecutionTraceStep>();
            var pendingUndoRecords = new List<UndoableActionRecord>();
            var summaries = new List<string>();
            var traceSync = new object();

            ExecutionStatus overallStatus = ExecutionStatus.Success;
            string? firstError = null;
            bool aborted = false;

            var effectiveSteps = rule.FlowSteps.Count > 0
                ? rule.FlowSteps
                : rule.Actions.OrderBy(a => a.Order).Select((a, idx) => new FlowStep
                {
                    Id = string.IsNullOrWhiteSpace(a.StepId) ? $"step_{idx + 1}" : a.StepId,
                    StepType = FlowStepType.Action,
                    Action = a
                }).ToList();

            try
            {
                await ExecuteFlowStepsAsync(
                    effectiveSteps,
                    "Main",
                    rule,
                    context,
                    traceSteps,
                    summaries,
                    pendingUndoRecords,
                    traceSync,
                    res =>
                    {
                        lock (traceSync)
                        {
                            if (res.Status is ExecutionStatus.Failed or ExecutionStatus.Blocked)
                            {
                                overallStatus = res.Status;
                                firstError ??= res.ErrorMessage ?? res.Message;
                                if (rule.StopOnActionError)
                                {
                                    aborted = true;
                                }
                            }
                            else if (res.Status == ExecutionStatus.Warning && overallStatus == ExecutionStatus.Success)
                            {
                                overallStatus = ExecutionStatus.Warning;
                            }
                        }
                    },
                    () => aborted,
                    ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_isPanicPaused || ct.IsCancellationRequested)
            {
                overallStatus = ExecutionStatus.Blocked;
                firstError ??= _isPanicPaused ? "Cancelado por Botón de Pánico." : "Ejecución cancelada.";
                lock (traceSync)
                {
                    summaries.Add($"[Pausa/Cancelación] {firstError}");
                }
            }
            finally
            {
                // Execute FinallyActions ("pase lo que pase, al final") unless Panic Pause or shutdown occurred
                if (rule.FinallyActions.Count > 0 && !_isPanicPaused && !_disposed)
                {
                    foreach (var finAction in rule.FinallyActions.OrderBy(a => a.Order))
                    {
                        var stepSw = Stopwatch.StartNew();
                        ActionExecutionOutcome finOutcome;
                        try
                        {
                            finOutcome = await ExecuteSingleActionWithWindowLockAsync(finAction, rule, context, CancellationToken.None).ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            finOutcome = new ActionExecutionOutcome(ExecutionStatus.Failed, $"Error en {finAction.Summary}", ex.Message);
                        }

                        var finStepId = string.IsNullOrWhiteSpace(finAction.StepId) ? $"finally_{finAction.Order + 1}" : finAction.StepId;
                        context.RecordStepOutcome(finStepId, finOutcome);
                        if (finOutcome.UndoRecord is not null)
                        {
                            pendingUndoRecords.Add(finOutcome.UndoRecord);
                        }

                        lock (traceSync)
                        {
                            traceSteps.Add(new ExecutionTraceStep
                            {
                                StepId = finStepId,
                                BranchPath = "Finally",
                                Label = finAction.Summary,
                                Status = finOutcome.Status,
                                Attempts = 1,
                                DurationMs = stepSw.ElapsedMilliseconds,
                                Message = finOutcome.Message,
                                OutputData = finOutcome.OutputData ?? new()
                            });
                            summaries.Add($"[Al final] {finAction.Summary} -> {finOutcome.Status}: {finOutcome.Message}");
                            if (finOutcome.Status is ExecutionStatus.Failed or ExecutionStatus.Blocked && overallStatus == ExecutionStatus.Success)
                            {
                                overallStatus = finOutcome.Status;
                                firstError ??= finOutcome.ErrorMessage ?? finOutcome.Message;
                            }
                            else if (finOutcome.Status == ExecutionStatus.Warning && overallStatus == ExecutionStatus.Success)
                            {
                                overallStatus = ExecutionStatus.Warning;
                            }
                        }
                    }
                }
            }

            var nextScheduled = rule.Trigger.Type == TriggerType.Schedule
                ? ScheduleHelper.CalculateNextExecutionUtc(rule.Trigger, DateTime.Now)
                : null;

            rule.LastExecutedUtc = context.NowUtc;
            rule.NextScheduledExecutionUtc = nextScheduled;
            await _ruleRepository.UpdateLastExecutedAsync(rule.Id, context.NowUtc, nextScheduled, CancellationToken.None).ConfigureAwait(false);
            await UpdateCachedRuleExecutionAsync(rule.Id, context.NowUtc, nextScheduled).ConfigureAwait(false);

            var actionSummary = rule.FlowSteps.Count > 0
                ? string.Join(" -> ", traceSteps.Select(s => s.Label))
                : string.Join(" | ", rule.Actions.OrderBy(a => a.Order).Select(a => a.Summary));
            var resultSummary = string.Join(Environment.NewLine, summaries);

            return await RecordLogAsync(
                rule,
                context,
                actionSummary,
                resultSummary,
                overallStatus,
                firstError,
                sw.ElapsedMilliseconds,
                traceSteps,
                conditionTrace,
                pendingUndoRecords,
                CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            _executingRules.TryRemove(rule.Id, out _);
        }
    }

    private async Task ExecuteFlowStepsAsync(
        IReadOnlyList<FlowStep> steps,
        string branchPath,
        AutomationRule rule,
        AutomationContext context,
        List<ExecutionTraceStep> traceSteps,
        List<string> summaries,
        List<UndoableActionRecord> pendingUndo,
        object traceSync,
        Action<ActionExecutionOutcome> onOutcomeStatus,
        Func<bool> shouldAbort,
        CancellationToken ct)
    {
        foreach (var step in steps)
        {
            if (_isPanicPaused || shouldAbort())
            {
                break;
            }
            ct.ThrowIfCancellationRequested();

            switch (step.StepType)
            {
                case FlowStepType.Action:
                {
                    await ExecuteActionStepWithRetryAndFallbackAsync(
                        step, branchPath, rule, context, traceSteps, summaries, pendingUndo, traceSync, onOutcomeStatus, ct)
                        .ConfigureAwait(false);
                    break;
                }

                case FlowStepType.IfElse:
                {
                    var stepSw = Stopwatch.StartNew();
                    bool passed = _conditionEvaluator.EvaluateConditionsWithTrace(
                        step.Conditions, step.ConditionMatchMode, rule, context, out var failReason, out _);
                    string chosenBranch = passed ? $"{branchPath} > If(Then)" : $"{branchPath} > If(Else)";

                    lock (traceSync)
                    {
                        traceSteps.Add(new ExecutionTraceStep
                        {
                            StepId = step.Id,
                            BranchPath = branchPath,
                            Label = string.IsNullOrWhiteSpace(step.Label) ? step.Summary : step.Label,
                            Status = ExecutionStatus.Success,
                            Attempts = 1,
                            DurationMs = stepSw.ElapsedMilliseconds,
                            Message = passed ? "Rama Sí tomada." : $"Rama No tomada ({failReason ?? "condición falsa"})."
                        });
                    }

                    var targetList = passed ? step.ThenSteps : step.ElseSteps;
                    if (targetList.Count > 0)
                    {
                        await ExecuteFlowStepsAsync(
                            targetList, chosenBranch, rule, context, traceSteps, summaries, pendingUndo, traceSync, onOutcomeStatus, shouldAbort, ct)
                            .ConfigureAwait(false);
                    }
                    break;
                }

                case FlowStepType.LoopUntil:
                {
                    int maxIter = Math.Clamp(step.MaxIterations, 1, 50);
                    int intervalSec = Math.Clamp(step.LoopIntervalSeconds, 0, 300);
                    int ran = 0;
                    bool metUntil = false;
                    var loopSw = Stopwatch.StartNew();

                    for (int iter = 1; iter <= maxIter; iter++)
                    {
                        if (_isPanicPaused || shouldAbort()) break;
                        ct.ThrowIfCancellationRequested();

                        ran = iter;
                        if (step.ThenSteps.Count > 0)
                        {
                            await ExecuteFlowStepsAsync(
                                step.ThenSteps, $"{branchPath} > Loop[{iter}]", rule, context, traceSteps, summaries, pendingUndo, traceSync, onOutcomeStatus, shouldAbort, ct)
                                .ConfigureAwait(false);
                        }

                        if (step.Conditions.Count > 0)
                        {
                            if (_conditionEvaluator.EvaluateConditionsWithTrace(step.Conditions, step.ConditionMatchMode, rule, context, out _, out _))
                            {
                                metUntil = true;
                                break;
                            }
                        }

                        if (iter < maxIter && intervalSec > 0)
                        {
                            await Task.Delay(TimeSpan.FromSeconds(intervalSec), ct).ConfigureAwait(false);
                        }
                    }

                    lock (traceSync)
                    {
                        traceSteps.Add(new ExecutionTraceStep
                        {
                            StepId = step.Id,
                            BranchPath = branchPath,
                            Label = string.IsNullOrWhiteSpace(step.Label) ? step.Summary : step.Label,
                            Status = ExecutionStatus.Success,
                            Attempts = ran,
                            DurationMs = loopSw.ElapsedMilliseconds,
                            Message = metUntil ? $"Bucle finalizado por condición ({ran} iteraciones)." : $"Bucle completó límite ({ran}/{maxIter})."
                        });
                    }
                    break;
                }

                case FlowStepType.WaitForCondition:
                {
                    int timeoutSec = Math.Clamp(step.WaitTimeoutSeconds, 1, 3600);
                    int pollSec = Math.Clamp(step.LoopIntervalSeconds, 1, 30);
                    var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
                    var waitSw = Stopwatch.StartNew();
                    bool conditionMet = false;
                    int checks = 0;

                    while (!ct.IsCancellationRequested && !_isPanicPaused)
                    {
                        checks++;
                        var evalCtx = checks == 1 ? context : await RefreshSnapshotContextAsync(context, ct).ConfigureAwait(false);
                        if (_conditionEvaluator.EvaluateConditionsWithTrace(step.Conditions, step.ConditionMatchMode, rule, evalCtx, out _, out _))
                        {
                            conditionMet = true;
                            break;
                        }

                        var remainingWait = deadline - DateTime.UtcNow;
                        if (remainingWait <= TimeSpan.Zero)
                        {
                            break;
                        }

                        var delay = remainingWait < TimeSpan.FromSeconds(pollSec)
                            ? remainingWait
                            : TimeSpan.FromSeconds(pollSec);
                        await Task.Delay(delay, ct).ConfigureAwait(false);
                    }

                    var status = conditionMet ? ExecutionStatus.Success : ExecutionStatus.Warning;
                    var msg = conditionMet
                        ? $"Condición cumplida tras {checks} comprobaciones ({waitSw.ElapsedMilliseconds}ms)."
                        : $"Tiempo de espera agotado ({timeoutSec}s).";
                    var outcome = new ActionExecutionOutcome(status, msg, OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["condition_met"] = conditionMet ? "true" : "false",
                        ["checks"] = checks.ToString()
                    });
                    context.RecordStepOutcome(step.Id, outcome);
                    onOutcomeStatus(outcome);

                    lock (traceSync)
                    {
                        traceSteps.Add(new ExecutionTraceStep
                        {
                            StepId = step.Id,
                            BranchPath = branchPath,
                            Label = string.IsNullOrWhiteSpace(step.Label) ? step.Summary : step.Label,
                            Status = status,
                            Attempts = checks,
                            DurationMs = waitSw.ElapsedMilliseconds,
                            Message = msg,
                            OutputData = outcome.OutputData ?? new()
                        });
                        summaries.Add($"{step.Summary} -> {status}: {msg}");
                    }

                    if (conditionMet && step.ThenSteps.Count > 0)
                    {
                        await ExecuteFlowStepsAsync(
                            step.ThenSteps, $"{branchPath} > Wait(Met)", rule, context, traceSteps, summaries, pendingUndo, traceSync, onOutcomeStatus, shouldAbort, ct)
                            .ConfigureAwait(false);
                    }
                    else if (!conditionMet && step.ElseSteps.Count > 0)
                    {
                        await ExecuteFlowStepsAsync(
                            step.ElseSteps, $"{branchPath} > Wait(Timeout)", rule, context, traceSteps, summaries, pendingUndo, traceSync, onOutcomeStatus, shouldAbort, ct)
                            .ConfigureAwait(false);
                    }
                    break;
                }

                case FlowStepType.Parallel:
                {
                    var parSw = Stopwatch.StartNew();
                    var branchTasks = step.ParallelBranches.Select((branch, idx) =>
                        ExecuteFlowStepsAsync(
                            branch,
                            $"{branchPath} > Parallel[{idx + 1}]",
                            rule,
                            context,
                            traceSteps,
                            summaries,
                            pendingUndo,
                            traceSync,
                            onOutcomeStatus,
                            shouldAbort,
                            ct));

                    await Task.WhenAll(branchTasks).ConfigureAwait(false);

                    lock (traceSync)
                    {
                        traceSteps.Add(new ExecutionTraceStep
                        {
                            StepId = step.Id,
                            BranchPath = $"{branchPath} > Join",
                            Label = string.IsNullOrWhiteSpace(step.Label) ? "Unión paralela" : $"{step.Label} (Join)",
                            Status = ExecutionStatus.Success,
                            Attempts = 1,
                            DurationMs = parSw.ElapsedMilliseconds,
                            Message = $"{step.ParallelBranches.Count} ramas sincronizadas."
                        });
                    }
                    break;
                }
            }
        }
    }

    private async Task ExecuteActionStepWithRetryAndFallbackAsync(
        FlowStep step,
        string branchPath,
        AutomationRule rule,
        AutomationContext context,
        List<ExecutionTraceStep> traceSteps,
        List<string> summaries,
        List<UndoableActionRecord> pendingUndo,
        object traceSync,
        Action<ActionExecutionOutcome> onOutcomeStatus,
        CancellationToken ct)
    {
        int maxRetries = Math.Clamp(step.RetryCount, 0, 5);
        int baseDelaySec = Math.Clamp(step.RetryDelaySeconds, 1, 120);
        int attempts = 0;
        var stepSw = Stopwatch.StartNew();
        ActionExecutionOutcome outcome = new(ExecutionStatus.Failed, "Sin ejecución");

        for (int attempt = 0; attempt <= maxRetries; attempt++)
        {
            if (_isPanicPaused) break;
            ct.ThrowIfCancellationRequested();
            attempts = attempt + 1;

            try
            {
                outcome = await ExecuteSingleActionWithWindowLockAsync(step.Action, rule, context, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                outcome = new ActionExecutionOutcome(ExecutionStatus.Failed, $"Error en {step.Action.Summary}", ex.Message);
            }

            if (outcome.Status is ExecutionStatus.Success or ExecutionStatus.Warning or ExecutionStatus.Skipped)
            {
                break;
            }

            if (attempt < maxRetries)
            {
                int delaySeconds = step.UseExponentialBackoff
                    ? Math.Min(300, baseDelaySec * (1 << attempt))
                    : baseDelaySec;
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), ct).ConfigureAwait(false);
            }
        }

        var effectiveStepId = !string.IsNullOrWhiteSpace(step.Action.StepId) ? step.Action.StepId : step.Id;
        context.RecordStepOutcome(effectiveStepId, outcome);
        if (outcome.UndoRecord is not null)
        {
            lock (traceSync)
            {
                pendingUndo.Add(outcome.UndoRecord);
            }
        }

        lock (traceSync)
        {
            traceSteps.Add(new ExecutionTraceStep
            {
                StepId = effectiveStepId,
                BranchPath = branchPath,
                Label = string.IsNullOrWhiteSpace(step.Label) ? step.Action.Summary : step.Label,
                Status = outcome.Status,
                Attempts = attempts,
                DurationMs = stepSw.ElapsedMilliseconds,
                Message = outcome.Message,
                OutputData = outcome.OutputData ?? new()
            });
            summaries.Add($"{step.Action.Summary} (intentos: {attempts}) -> {outcome.Status}: {outcome.Message}");
        }

        // Alternative fallback route ("si falla A, probá B")
        if ((outcome.Status is ExecutionStatus.Failed or ExecutionStatus.Blocked) && step.FallbackAction is not null && !_isPanicPaused)
        {
            var fbSw = Stopwatch.StartNew();
            ActionExecutionOutcome fbOutcome;
            try
            {
                fbOutcome = await ExecuteSingleActionWithWindowLockAsync(step.FallbackAction, rule, context, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                fbOutcome = new ActionExecutionOutcome(ExecutionStatus.Failed, $"Error en alternativa {step.FallbackAction.Summary}", ex.Message);
            }

            var fbStepId = !string.IsNullOrWhiteSpace(step.FallbackAction.StepId)
                ? step.FallbackAction.StepId
                : $"{effectiveStepId}_fallback";
            context.RecordStepOutcome(fbStepId, fbOutcome);
            if (fbOutcome.UndoRecord is not null)
            {
                lock (traceSync)
                {
                    pendingUndo.Add(fbOutcome.UndoRecord);
                }
            }

            lock (traceSync)
            {
                traceSteps.Add(new ExecutionTraceStep
                {
                    StepId = fbStepId,
                    BranchPath = $"{branchPath} > Fallback",
                    Label = step.FallbackAction.Summary,
                    Status = fbOutcome.Status,
                    Attempts = 1,
                    DurationMs = fbSw.ElapsedMilliseconds,
                    Message = fbOutcome.Message,
                    OutputData = fbOutcome.OutputData ?? new()
                });
                summaries.Add($"[Alternativa] {step.FallbackAction.Summary} -> {fbOutcome.Status}: {fbOutcome.Message}");
            }

            // Fallback recovery overrides failure when fallback succeeded
            onOutcomeStatus(fbOutcome);
            return;
        }

        onOutcomeStatus(outcome);
    }

    private async Task<ActionExecutionOutcome> ExecuteSingleActionWithWindowLockAsync(
        ActionConfig action,
        AutomationRule rule,
        AutomationContext context,
        CancellationToken ct)
    {
        var lockKey = ResolveTargetWindowLockKey(action);
        if (lockKey is null)
        {
            return await _actionExecutor.ExecuteAsync(action, rule, context, ct).ConfigureAwait(false);
        }

        var sem = _windowLocks.GetOrAdd(lockKey, _ => new SemaphoreSlim(1, 1));
        await sem.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await _actionExecutor.ExecuteAsync(action, rule, context, ct).ConfigureAwait(false);
        }
        finally
        {
            sem.Release();
        }
    }

    private static string? ResolveTargetWindowLockKey(ActionConfig action)
    {
        if (action.Type is not (ActionType.FocusWindow
            or ActionType.MinimizeWindow
            or ActionType.MaximizeWindow
            or ActionType.CloseWindowByTitle
            or ActionType.CloseApplication
            or ActionType.MoveWindowToMonitor
            or ActionType.ToggleWindowAlwaysOnTop
            or ActionType.ResizeWindowByProfile))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(action.TargetTabId))
        {
            return $"tab:{action.TargetTabId.Trim().ToLowerInvariant()}";
        }
        if (!string.IsNullOrWhiteSpace(action.ExecutablePathOrProcess))
        {
            return $"proc:{SecurityGuard.NormalizeProcessName(action.ExecutablePathOrProcess).ToLowerInvariant()}";
        }
        if (!string.IsNullOrWhiteSpace(action.TargetWindowTitle))
        {
            return $"title:{action.TargetWindowTitle.Trim().ToLowerInvariant()}";
        }
        return null;
    }

    private async Task<RuleExecutionLog> RecordLogAsync(
        AutomationRule rule,
        AutomationContext context,
        string actionPerformed,
        string resultMessage,
        ExecutionStatus status,
        string? errorMessage,
        long durationMs,
        List<ExecutionTraceStep>? executionTrace,
        List<ConditionTraceEntry>? conditionTrace,
        List<UndoableActionRecord>? pendingUndo,
        CancellationToken ct)
    {
        var windowSnap = context.TriggerWindow ?? context.ForegroundWindow;
        var ctxProc = windowSnap?.ProcessName ?? context.TriggerProcessName;
        var ctxTitle = windowSnap?.WindowTitle;
        var ctxTabId = windowSnap?.ResolvedTabUniqueId
            ?? (!string.IsNullOrWhiteSpace(ctxProc) ? TabIdentityService.ComputeTabUniqueId(ctxProc, ctxTitle) : null);

        var log = new RuleExecutionLog
        {
            RuleId = rule.Id,
            RuleName = rule.Name,
            TriggerSource = context.TriggerSource,
            ExecutedAtUtc = context.NowUtc,
            ActionPerformed = actionPerformed,
            ResultMessage = resultMessage,
            Status = status,
            ErrorMessage = errorMessage,
            DurationMs = durationMs,
            ContextProcessName = ctxProc,
            ContextWindowTitle = ctxTitle,
            ContextTabId = ctxTabId,
            HasUndoableActions = pendingUndo is { Count: > 0 }
        };

        if (executionTrace is { Count: > 0 })
        {
            log.ExecutionTrace = executionTrace;
        }
        if (conditionTrace is { Count: > 0 })
        {
            log.ConditionTrace = conditionTrace;
        }

        try
        {
            await _logRepository.InsertAsync(log, ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(AutomationEngine), "Error guardando historial de ejecución.", ex);
        }

        if (pendingUndo is { Count: > 0 } && _undoService is not null)
        {
            foreach (var u in pendingUndo)
            {
                u.ExecutionLogId = log.Id;
            }
            _undoService.RegisterUndoActions(pendingUndo);
        }

        RuleExecuted?.Invoke(this, log);
        return log;
    }

    private async Task<AutomationContext> BuildCurrentContextAsync(
        string triggerSource,
        bool isManualTest = false,
        ForegroundWindowInfo? triggerWindow = null,
        string? triggerProcessName = null,
        string? triggerFilePath = null,
        string? triggerDriveLetter = null,
        string? clipboardPreview = null,
        CancellationToken ct = default)
    {
        var fg = _monitorService.CurrentForegroundWindow ?? _windowDetector.GetForegroundWindowInfo();
        var openWindows = _windowDetector.GetOpenWindows();
        var dailyActive = await GetDailyActiveDurationAsync(ct).ConfigureAwait(false);
        var env = _systemEventSource?.GetCurrentSnapshot();
        var power = _latestPowerState ?? _powerStatusProvider?.GetPowerState();
        var activeProfile = _contextProfileService?.ActiveProfile;

        return new AutomationContext
        {
            NowLocal = DateTime.Now,
            NowUtc = DateTime.UtcNow,
            TriggerSource = triggerSource,
            TriggerProcessName = triggerProcessName,
            ForegroundWindow = fg,
            TriggerWindow = triggerWindow ?? fg,
            RunningProcesses = _windowDetector.GetRunningProcessNames(),
            OpenWindows = openWindows,
            IsUserIdle = _monitorService.IsUserIdle,
            IdleDuration = _idleDetector.GetIdleDuration(),
            ContinuousActivity = _monitorService.CurrentContinuousActivity,
            DailyActiveDuration = dailyActive,
            IsManualTest = isManualTest,
            TriggerRuleCallback = ExecuteChainedRuleAsync,
            VariableService = _variableService,
            ActiveContextProfileId = activeProfile?.Id,
            ActiveContextProfileName = activeProfile?.Name ?? string.Empty,
            CurrentWifiSsid = env?.WifiSsid,
            IsWifiConnected = env?.IsWifiConnected ?? false,
            IsOnBattery = power?.IsOnBattery ?? _monitorService.IsOnBattery,
            BatteryPercent = power?.BatteryPercent ?? -1,
            ExternalMonitorCount = env?.MonitorCount ?? 1,
            IsCameraActive = env?.IsCameraActive ?? false,
            IsMicrophoneActive = env?.IsMicrophoneActive ?? false,
            TriggerFilePath = triggerFilePath,
            TriggerDriveLetter = triggerDriveLetter,
            ClipboardPreview = clipboardPreview
        };
    }

    private async Task<AutomationContext> RefreshSnapshotContextAsync(AutomationContext source, CancellationToken ct)
    {
        var fg = _windowDetector.GetForegroundWindowInfo() ?? _monitorService.CurrentForegroundWindow;
        var dailyActive = await GetDailyActiveDurationAsync(ct).ConfigureAwait(false);
        var env = _systemEventSource?.GetCurrentSnapshot();
        var power = _latestPowerState ?? _powerStatusProvider?.GetPowerState();
        var activeProfile = _contextProfileService?.ActiveProfile;

        var fresh = new AutomationContext
        {
            NowLocal = DateTime.Now,
            NowUtc = DateTime.UtcNow,
            TriggerSource = source.TriggerSource,
            TriggerProcessName = source.TriggerProcessName,
            ForegroundWindow = fg,
            TriggerWindow = source.TriggerWindow,
            RunningProcesses = _windowDetector.GetRunningProcessNames(),
            OpenWindows = _windowDetector.GetOpenWindows(),
            IsUserIdle = _idleDetector.GetIdleDuration() >= TimeSpan.FromSeconds(_settingsService.Current.IdleThresholdSeconds),
            IdleDuration = _idleDetector.GetIdleDuration(),
            ContinuousActivity = _monitorService.CurrentContinuousActivity,
            DailyActiveDuration = dailyActive,
            IsManualTest = source.IsManualTest,
            RecursionDepth = source.RecursionDepth,
            VisitedRuleIds = new HashSet<Guid>(source.VisitedRuleIds),
            TriggerRuleCallback = source.TriggerRuleCallback,
            CurrentRuleId = source.CurrentRuleId,
            VariableService = source.VariableService,
            LastStepStatus = source.LastStepStatus,
            LastStepError = source.LastStepError,
            ActiveContextProfileId = activeProfile?.Id ?? source.ActiveContextProfileId,
            ActiveContextProfileName = activeProfile?.Name ?? source.ActiveContextProfileName,
            CurrentWifiSsid = env?.WifiSsid ?? source.CurrentWifiSsid,
            IsWifiConnected = env?.IsWifiConnected ?? source.IsWifiConnected,
            IsOnBattery = power?.IsOnBattery ?? source.IsOnBattery,
            BatteryPercent = power?.BatteryPercent ?? source.BatteryPercent,
            ExternalMonitorCount = env?.MonitorCount ?? source.ExternalMonitorCount,
            IsCameraActive = env?.IsCameraActive ?? source.IsCameraActive,
            IsMicrophoneActive = env?.IsMicrophoneActive ?? source.IsMicrophoneActive,
            TriggerFilePath = source.TriggerFilePath,
            TriggerDriveLetter = source.TriggerDriveLetter,
            ClipboardPreview = source.ClipboardPreview
        };

        foreach (var kv in source.LastOutputs)
        {
            fresh.LastOutputs[kv.Key] = kv.Value;
        }
        foreach (var kv in source.StepOutputs)
        {
            fresh.StepOutputs[kv.Key] = kv.Value;
        }

        return fresh;
    }

    private async Task<TimeSpan> GetDailyActiveDurationAsync(CancellationToken ct)
    {
        if (_activityRepository is null)
        {
            return _monitorService.CurrentContinuousActivity;
        }

        try
        {
            var stats = await _activityRepository.GetDailyStatsAsync(
                DateTime.Today,
                excludeIdle: true,
                ct: ct).ConfigureAwait(false);
            return TimeSpan.FromSeconds(stats.TotalActiveSeconds);
        }
        catch
        {
            return _monitorService.CurrentContinuousActivity;
        }
    }

    private async Task<List<AutomationRule>> GetEnabledRulesSnapshotAsync()
    {
        await _rulesCacheLock.WaitAsync().ConfigureAwait(false);
        try
        {
            return _rulesCache
                .Where(r => r.IsEnabled)
                .OrderByDescending(r => r.Priority)
                .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(r => r.Clone())
                .ToList();
        }
        finally
        {
            _rulesCacheLock.Release();
        }
    }

    private async Task UpdateCachedRuleExecutionAsync(Guid ruleId, DateTime executedUtc, DateTime? nextScheduledUtc)
    {
        await _rulesCacheLock.WaitAsync().ConfigureAwait(false);
        try
        {
            var cached = _rulesCache.FirstOrDefault(r => r.Id == ruleId);
            if (cached is not null)
            {
                cached.LastExecutedUtc = executedUtc;
                cached.NextScheduledExecutionUtc = nextScheduledUtc;
            }
        }
        finally
        {
            _rulesCacheLock.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        _cts?.Cancel();
        _cts?.Dispose();
        _panicCts.Cancel();
        _panicCts.Dispose();
        _lifecycleLock.Dispose();
        _rulesCacheLock.Dispose();
    }
}
