using System.Diagnostics;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class ActivityMonitorService : IActivityMonitorService
{
    private readonly IWindowDetector _windowDetector;
    private readonly IIdleDetector _idleDetector;
    private readonly IActivityRepository _activityRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ISettingsService _settingsService;
    private readonly IAppLogger _logger;
    private readonly IWindowEventSource? _windowEventSource;
    private readonly IPowerStatusProvider? _powerStatusProvider;
    private readonly PrivacyFilterService _privacyFilter = new();

    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly SemaphoreSlim _wakeSignal = new(0, 1);
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    private long _defaultCategoryId = 1;
    private long _idleApplicationId;
    private ActivitySession? _currentSession;
    private DateTime _lastCheckpointUtc;
    private DateTime _continuousActivityStartUtc;
    private DateTime _lastProcessDiffUtc;
    private DateTime _lastPowerCheckUtc;
    private HashSet<string> _previousRunningProcesses = new(StringComparer.OrdinalIgnoreCase);

    private double _avgLatencyMs;
    private long _latencySamples;
    private bool _disposed;

    public bool IsRunning { get; private set; }
    public bool IsUserIdle { get; private set; }
    public bool IsGuestMode { get; private set; }
    public bool IsEventHookActive => _windowEventSource?.IsHookActive == true;
    public bool IsOnBattery { get; private set; }
    public double LastTickLatencyMs { get; private set; }
    public double AverageTickLatencyMs => _avgLatencyMs;
    public ForegroundWindowInfo? CurrentForegroundWindow { get; private set; }
    public ActivitySession? CurrentActiveSession => _currentSession;
    public TimeSpan CurrentContinuousActivity =>
        IsRunning && !IsUserIdle && !IsGuestMode && _continuousActivityStartUtc != default
            ? DateTime.UtcNow - _continuousActivityStartUtc
            : TimeSpan.Zero;

    public event EventHandler<bool>? MonitoringStateChanged;
    public event EventHandler<bool>? GuestModeChanged;
    public event EventHandler<ActivityStateChangedEventArgs>? ActivityUpdated;
    public event EventHandler<ForegroundWindowInfo>? ForegroundApplicationChanged;
    public event EventHandler<ForegroundWindowInfo>? WindowTitleChanged;
    public event EventHandler<ProcessLifecycleEventArgs>? ProcessLifecycleChanged;
    public event EventHandler<IdleTransitionEventArgs>? IdleStateChanged;
    public event EventHandler<TimeSpan>? ContinuousActivityTick;

    public ActivityMonitorService(
        IWindowDetector windowDetector,
        IIdleDetector idleDetector,
        IActivityRepository activityRepository,
        ICategoryRepository categoryRepository,
        ISettingsService settingsService,
        IAppLogger logger,
        IWindowEventSource? windowEventSource = null,
        IPowerStatusProvider? powerStatusProvider = null)
    {
        _windowDetector = windowDetector;
        _idleDetector = idleDetector;
        _activityRepository = activityRepository;
        _categoryRepository = categoryRepository;
        _settingsService = settingsService;
        _logger = logger;
        _windowEventSource = windowEventSource;
        _powerStatusProvider = powerStatusProvider ?? windowDetector as IPowerStatusProvider;

        IsGuestMode = settingsService.Current.IsGuestMode;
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

            var recovered = await _activityRepository.RecoverInterruptedSessionsAsync(ct).ConfigureAwait(false);
            if (recovered > 0)
            {
                _logger.Warning(nameof(ActivityMonitorService), $"Se recuperaron {recovered} sesiones interrumpidas de una ejecución anterior.");
            }

            var categories = await _categoryRepository.GetAllAsync(ct).ConfigureAwait(false);
            var fallback = categories.FirstOrDefault(c => c.IsDefault) ?? categories.FirstOrDefault();
            if (fallback is not null)
            {
                _defaultCategoryId = fallback.Id;
            }

            var idleApp = await _activityRepository.UpsertApplicationAsync(
                "__idle__",
                Localization.LocalizationManager.Get("Act_IdleTimeDisplay"),
                string.Empty,
                _defaultCategoryId,
                ct).ConfigureAwait(false);
            _idleApplicationId = idleApp.Id;

            _previousRunningProcesses = new HashSet<string>(_windowDetector.GetRunningProcessNames(), StringComparer.OrdinalIgnoreCase);
            _continuousActivityStartUtc = DateTime.UtcNow;
            _lastCheckpointUtc = DateTime.UtcNow;
            _lastProcessDiffUtc = DateTime.UtcNow;
            _lastPowerCheckUtc = DateTime.MinValue;
            IsUserIdle = false;
            IsGuestMode = _settingsService.Current.IsGuestMode;

            if (_windowEventSource is not null && _settingsService.Current.UseEventDrivenMonitoring)
            {
                _windowEventSource.WindowChanged += OnExternalWindowEvent;
                _windowEventSource.Start();
            }

            _cts = new CancellationTokenSource();
            IsRunning = true;
            _loopTask = Task.Run(() => MonitorLoopAsync(_cts.Token));

            MonitoringStateChanged?.Invoke(this, true);
            _logger.Info(nameof(ActivityMonitorService), IsEventHookActive
                ? "Monitor de actividad iniciado (modo por eventos Win32 + intervalo adaptativo)."
                : "Monitor de actividad iniciado (modo intervalo adaptativo).");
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
            if (_windowEventSource is not null)
            {
                _windowEventSource.WindowChanged -= OnExternalWindowEvent;
                _windowEventSource.Stop();
            }

            _cts?.Cancel();
            SignalWake();

            if (_loopTask is not null)
            {
                try
                {
                    await _loopTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            await CloseCurrentSessionAsync(DateTime.UtcNow, SessionState.Completed, CancellationToken.None)
                .ConfigureAwait(false);

            _cts?.Dispose();
            _cts = null;
            _loopTask = null;

            MonitoringStateChanged?.Invoke(this, false);
            _logger.Info(nameof(ActivityMonitorService), "Monitor de actividad detenido.");
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task SetGuestModeAsync(bool enabled, CancellationToken ct = default)
    {
        if (IsGuestMode == enabled)
        {
            return;
        }

        IsGuestMode = enabled;
        _settingsService.Current.IsGuestMode = enabled;

        if (enabled)
        {
            await CloseCurrentSessionAsync(DateTime.UtcNow, SessionState.Completed, ct).ConfigureAwait(false);
            CurrentForegroundWindow = null;
            _logger.Info(nameof(ActivityMonitorService), "Modo invitado activado: registro de actividad pausado.");
        }
        else
        {
            _continuousActivityStartUtc = DateTime.UtcNow;
            SignalWake();
            _logger.Info(nameof(ActivityMonitorService), "Modo invitado desactivado: registro de actividad reanudado.");
        }

        GuestModeChanged?.Invoke(this, enabled);
    }

    private void OnExternalWindowEvent(object? sender, WindowHookEventArgs e)
    {
        if (!IsRunning) return;
        SignalWake();
    }

    private void SignalWake()
    {
        try
        {
            if (_wakeSignal.CurrentCount == 0)
            {
                _wakeSignal.Release();
            }
        }
        catch (SemaphoreFullException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private async Task MonitorLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var settings = _settingsService.Current;
            var sw = Stopwatch.StartNew();

            try
            {
                await ProcessTickAsync(settings, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Error(nameof(ActivityMonitorService), "Error en ciclo de monitoreo.", ex);
            }
            finally
            {
                sw.Stop();
                RecordLatencySample(sw.Elapsed.TotalMilliseconds);
            }

            int delayMs = ComputeAdaptiveIntervalMs(settings);
            try
            {
                await _wakeSignal.WaitAsync(delayMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private int ComputeAdaptiveIntervalMs(AppSettings settings)
    {
        int baseMs = Math.Clamp(settings.MonitoringIntervalMs, 250, 10000);

        // When event hook is active, active background polling can safely sleep longer to keep CPU < 1%
        int effective = IsEventHookActive ? Math.Max(baseMs, 1500) : baseMs;

        if (IsGuestMode)
        {
            return Math.Max(effective, 4000);
        }

        if (IsUserIdle)
        {
            effective = Math.Max(effective * 3, 4000);
        }

        if (IsOnBattery)
        {
            effective = Math.Max(effective * 2, 2500);
        }

        if (settings.PowerSavingMode)
        {
            effective = Math.Max(effective * 2, 3500);
        }

        return Math.Clamp(effective, 250, 10000);
    }

    private void RecordLatencySample(double elapsedMs)
    {
        LastTickLatencyMs = Math.Round(elapsedMs, 2);
        _latencySamples++;
        double alpha = _latencySamples < 10 ? 1.0 / _latencySamples : 0.15;
        _avgLatencyMs = Math.Round((_avgLatencyMs * (1.0 - alpha)) + (elapsedMs * alpha), 2);
    }

    private async Task ProcessTickAsync(AppSettings settings, CancellationToken ct)
    {
        var nowUtc = DateTime.UtcNow;

        if ((nowUtc - _lastPowerCheckUtc).TotalSeconds >= 20 && _powerStatusProvider is not null)
        {
            _lastPowerCheckUtc = nowUtc;
            IsOnBattery = _powerStatusProvider.GetPowerState().IsOnBattery;
        }

        if (IsGuestMode || settings.IsGuestMode)
        {
            if (_currentSession is not null)
            {
                await CloseCurrentSessionAsync(nowUtc, SessionState.Completed, ct).ConfigureAwait(false);
            }

            ActivityUpdated?.Invoke(this, new ActivityStateChangedEventArgs
            {
                CurrentWindow = null,
                IsIdle = false,
                IsGuestMode = true,
                CurrentIdleDuration = TimeSpan.Zero,
                ContinuousActivityDuration = TimeSpan.Zero,
                CurrentSession = null
            });
            return;
        }

        var idleDuration = _idleDetector.GetIdleDuration();
        var idleThreshold = TimeSpan.FromSeconds(settings.IdleThresholdSeconds);
        bool nowIdle = idleDuration >= idleThreshold;

        // 1. Detect process start/close diffs adaptively (1.5s active, 4s battery/saving)
        double processIntervalSeconds = (IsOnBattery || settings.PowerSavingMode) ? 4.0 : 1.5;
        if ((nowUtc - _lastProcessDiffUtc).TotalSeconds >= processIntervalSeconds)
        {
            _lastProcessDiffUtc = nowUtc;
            DetectProcessChanges();
        }

        // 2. Handle Idle <-> Active transitions
        if (nowIdle && !IsUserIdle)
        {
            IsUserIdle = true;

            var effectiveActiveEnd = nowUtc - idleDuration;
            if (_currentSession is not null && effectiveActiveEnd < _currentSession.StartTimeUtc)
            {
                effectiveActiveEnd = _currentSession.StartTimeUtc;
            }

            await CloseCurrentSessionAsync(effectiveActiveEnd, SessionState.Completed, ct).ConfigureAwait(false);

            if (settings.RecordIdleSeparately)
            {
                await StartIdleSessionAsync(effectiveActiveEnd, nowUtc, ct).ConfigureAwait(false);
            }

            IdleStateChanged?.Invoke(this, new IdleTransitionEventArgs
            {
                IsNowIdle = true,
                PreviousIdleDuration = idleDuration
            });
        }
        else if (!nowIdle && IsUserIdle)
        {
            var previousIdle = _currentSession is { IsIdle: true }
                ? nowUtc - _currentSession.StartTimeUtc
                : idleThreshold;

            IsUserIdle = false;
            _continuousActivityStartUtc = nowUtc;

            await CloseCurrentSessionAsync(nowUtc, SessionState.Idle, ct).ConfigureAwait(false);

            IdleStateChanged?.Invoke(this, new IdleTransitionEventArgs
            {
                IsNowIdle = false,
                PreviousIdleDuration = previousIdle
            });
        }

        // 3. Foreground window tracking while user is active
        if (!IsUserIdle)
        {
            var fg = _windowDetector.GetForegroundWindowInfo();
            var previousFg = CurrentForegroundWindow;
            CurrentForegroundWindow = fg;

            if (fg is not null && !string.IsNullOrWhiteSpace(fg.ProcessName))
            {
                var (persistedTitle, persistedTabId) = _privacyFilter.FilterForPersistence(
                    fg.ProcessName,
                    fg.WindowTitle,
                    settings);

                bool appChanged = _currentSession is null ||
                                  _currentSession.IsIdle ||
                                  !string.Equals(_currentSession.ProcessName, fg.ProcessName, StringComparison.OrdinalIgnoreCase);

                bool liveTitleChanged = previousFg is null ||
                                        !string.Equals(previousFg.ProcessName, fg.ProcessName, StringComparison.OrdinalIgnoreCase) ||
                                        !string.Equals(previousFg.WindowTitle ?? string.Empty, fg.WindowTitle ?? string.Empty, StringComparison.Ordinal);

                bool capturePersistedTitle = settings.CaptureWindowTitles && !settings.CountOnlyMode && persistedTitle is not null;
                var currentUnprotectedTitle = _privacyFilter.UnprotectForDisplay(_currentSession?.WindowTitle);
                bool persistedTitleChanged = capturePersistedTitle &&
                                             _currentSession is not null &&
                                             !string.Equals(currentUnprotectedTitle ?? string.Empty, fg.WindowTitle, StringComparison.Ordinal);

                if (appChanged)
                {
                    await CloseCurrentSessionAsync(nowUtc, SessionState.Completed, ct).ConfigureAwait(false);
                    await StartActiveSessionAsync(fg, persistedTitle, persistedTabId, nowUtc, ct).ConfigureAwait(false);
                    ForegroundApplicationChanged?.Invoke(this, fg);
                    WindowTitleChanged?.Invoke(this, fg);
                }
                else if (persistedTitleChanged && _currentSession is not null)
                {
                    _currentSession.WindowTitle = persistedTitle;
                    _currentSession.TabIdentifier = persistedTabId;
                    await CheckpointSessionAsync(nowUtc, ct).ConfigureAwait(false);
                    WindowTitleChanged?.Invoke(this, fg);
                }
                else
                {
                    if (previousFg is not null && !string.Equals(previousFg.ProcessName, fg.ProcessName, StringComparison.OrdinalIgnoreCase))
                    {
                        ForegroundApplicationChanged?.Invoke(this, fg);
                    }
                    if (liveTitleChanged)
                    {
                        WindowTitleChanged?.Invoke(this, fg);
                    }
                }
            }

            var continuous = nowUtc - _continuousActivityStartUtc;
            ContinuousActivityTick?.Invoke(this, continuous);
        }

        // 4. Periodic checkpoint every 15s (or 30s in PowerSaving) for crash safety
        double checkpointSec = settings.PowerSavingMode ? 30 : 15;
        if (_currentSession is not null && (nowUtc - _lastCheckpointUtc).TotalSeconds >= checkpointSec)
        {
            await CheckpointSessionAsync(nowUtc, ct).ConfigureAwait(false);
        }

        ActivityUpdated?.Invoke(this, new ActivityStateChangedEventArgs
        {
            CurrentWindow = CurrentForegroundWindow,
            IsIdle = IsUserIdle,
            IsGuestMode = IsGuestMode,
            CurrentIdleDuration = idleDuration,
            ContinuousActivityDuration = CurrentContinuousActivity,
            CurrentSession = _currentSession
        });
    }

    private void DetectProcessChanges()
    {
        try
        {
            var currentProcesses = new HashSet<string>(_windowDetector.GetRunningProcessNames(), StringComparer.OrdinalIgnoreCase);

            foreach (var started in currentProcesses.Except(_previousRunningProcesses, StringComparer.OrdinalIgnoreCase))
            {
                ProcessLifecycleChanged?.Invoke(this, new ProcessLifecycleEventArgs
                {
                    ProcessName = started,
                    IsStarted = true
                });
            }

            foreach (var closed in _previousRunningProcesses.Except(currentProcesses, StringComparer.OrdinalIgnoreCase))
            {
                ProcessLifecycleChanged?.Invoke(this, new ProcessLifecycleEventArgs
                {
                    ProcessName = closed,
                    IsStarted = false
                });
            }

            _previousRunningProcesses = currentProcesses;
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(ActivityMonitorService), $"Error comparando procesos activos: {ex.Message}");
        }
    }

    private async Task StartActiveSessionAsync(
        ForegroundWindowInfo fg,
        string? persistedTitle,
        string persistedTabId,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var app = await _activityRepository.UpsertApplicationAsync(
            fg.ProcessName,
            fg.ApplicationName,
            fg.ExecutablePath,
            _defaultCategoryId,
            ct).ConfigureAwait(false);

        if (app.IsExcluded)
        {
            _currentSession = null;
            return;
        }

        var session = new ActivitySession
        {
            ApplicationId = app.Id,
            ProcessName = app.ProcessName,
            ApplicationName = app.DisplayName,
            ExecutablePath = app.ExecutablePath,
            WindowTitle = persistedTitle,
            TabIdentifier = persistedTabId,
            CategoryId = app.CategoryId,
            CategoryName = app.CategoryName,
            CategoryColorHex = app.CategoryColorHex,
            StartTimeUtc = nowUtc,
            EndTimeUtc = nowUtc,
            DurationSeconds = 0,
            State = SessionState.Active,
            IsIdle = false
        };

        await _activityRepository.InsertSessionAsync(session, ct).ConfigureAwait(false);
        _currentSession = session;
        _lastCheckpointUtc = nowUtc;
    }

    private async Task StartIdleSessionAsync(DateTime idleStartUtc, DateTime nowUtc, CancellationToken ct)
    {
        var session = new ActivitySession
        {
            ApplicationId = _idleApplicationId,
            ProcessName = "__idle__",
            ApplicationName = Localization.LocalizationManager.Get("Act_IdleTimeDisplay"),
            ExecutablePath = string.Empty,
            WindowTitle = null,
            TabIdentifier = "SYS-IDLE-0000",
            CategoryId = _defaultCategoryId,
            CategoryName = "Otros",
            CategoryColorHex = "#64748B",
            StartTimeUtc = idleStartUtc,
            EndTimeUtc = nowUtc,
            DurationSeconds = Math.Max(0, (long)Math.Round((nowUtc - idleStartUtc).TotalSeconds)),
            State = SessionState.Active,
            IsIdle = true
        };

        await _activityRepository.InsertSessionAsync(session, ct).ConfigureAwait(false);
        _currentSession = session;
        _lastCheckpointUtc = nowUtc;
    }

    private async Task CheckpointSessionAsync(DateTime nowUtc, CancellationToken ct)
    {
        if (_currentSession is null)
        {
            return;
        }

        _currentSession.EndTimeUtc = nowUtc;
        _currentSession.DurationSeconds = Math.Max(0, (long)Math.Round((nowUtc - _currentSession.StartTimeUtc).TotalSeconds));
        await _activityRepository.UpdateSessionAsync(_currentSession, ct).ConfigureAwait(false);
        _lastCheckpointUtc = nowUtc;
    }

    private async Task CloseCurrentSessionAsync(DateTime endTimeUtc, SessionState finalState, CancellationToken ct)
    {
        if (_currentSession is null)
        {
            return;
        }

        var safeEnd = endTimeUtc >= _currentSession.StartTimeUtc ? endTimeUtc : _currentSession.StartTimeUtc;
        _currentSession.EndTimeUtc = safeEnd;
        _currentSession.DurationSeconds = Math.Max(1, (long)Math.Round((safeEnd - _currentSession.StartTimeUtc).TotalSeconds));
        _currentSession.State = _currentSession.IsIdle ? SessionState.Idle : finalState;

        await _activityRepository.UpdateSessionAsync(_currentSession, ct).ConfigureAwait(false);
        _currentSession = null;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        if (_windowEventSource is not null)
        {
            _windowEventSource.WindowChanged -= OnExternalWindowEvent;
        }
        _cts?.Cancel();
        SignalWake();
        _cts?.Dispose();
        _wakeSignal.Dispose();
        _lifecycleLock.Dispose();
    }
}
