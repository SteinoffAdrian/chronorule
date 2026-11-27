using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Infrastructure;

public sealed class Win32WindowEventSource : IWindowEventSource
{
    private readonly IAppLogger _logger;
    private readonly object _sync = new();

    private Thread? _hookThread;
    private uint _hookThreadId;
    private nint _foregroundHook;
    private nint _titleHook;
    private NativeMethods.WinEventDelegate? _winEventDelegate;
    private long _lastSignalTicks;
    private bool _disposed;

    public bool IsHookActive { get; private set; }
    public event EventHandler<WindowHookEventArgs>? WindowChanged;

    public Win32WindowEventSource(IAppLogger logger)
    {
        _logger = logger;
    }

    public void Start()
    {
        lock (_sync)
        {
            if (_disposed || IsHookActive || !OperatingSystem.IsWindows())
            {
                return;
            }

            var ready = new ManualResetEventSlim(false);
            _hookThread = new Thread(() => RunHookMessageLoop(ready))
            {
                Name = "ChronoRule.WinEventHook",
                IsBackground = true
            };
            _hookThread.SetApartmentState(ApartmentState.STA);
            _hookThread.Start();
            ready.Wait(TimeSpan.FromSeconds(2));
            ready.Dispose();
        }
    }

    public void Stop()
    {
        Thread? threadToJoin = null;
        lock (_sync)
        {
            if (_hookThread is null)
            {
                return;
            }

            if (_hookThreadId != 0)
            {
                NativeMethods.PostThreadMessageW(_hookThreadId, NativeMethods.WmQuit, nint.Zero, nint.Zero);
            }
            threadToJoin = _hookThread;
            _hookThread = null;
        }

        if (threadToJoin is not null && Thread.CurrentThread != threadToJoin)
        {
            threadToJoin.Join(TimeSpan.FromSeconds(1));
        }

        IsHookActive = false;
    }

    private void RunHookMessageLoop(ManualResetEventSlim ready)
    {
        try
        {
            _hookThreadId = NativeMethods.GetCurrentThreadId();
            _winEventDelegate = OnWinEvent;

            uint flags = NativeMethods.WinEventOutOfContext | NativeMethods.WinEventSkipOwnProcess;
            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EventSystemForeground,
                NativeMethods.EventSystemForeground,
                nint.Zero,
                _winEventDelegate,
                0,
                0,
                flags);

            _titleHook = NativeMethods.SetWinEventHook(
                NativeMethods.EventObjectNameChange,
                NativeMethods.EventObjectNameChange,
                nint.Zero,
                _winEventDelegate,
                0,
                0,
                flags);

            IsHookActive = _foregroundHook != nint.Zero;
            ready.Set();

            if (!IsHookActive)
            {
                _logger.Warning(nameof(Win32WindowEventSource), "No se pudo registrar SetWinEventHook; se usará modo adaptativo estándar.");
                return;
            }

            while (NativeMethods.GetMessageW(out var msg, nint.Zero, 0, 0) > 0)
            {
                NativeMethods.TranslateMessage(ref msg);
                NativeMethods.DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(Win32WindowEventSource), $"Error en hilo de eventos Win32: {ex.Message}");
            if (!ready.IsSet)
            {
                ready.Set();
            }
        }
        finally
        {
            if (_foregroundHook != nint.Zero)
            {
                NativeMethods.UnhookWinEvent(_foregroundHook);
                _foregroundHook = nint.Zero;
            }
            if (_titleHook != nint.Zero)
            {
                NativeMethods.UnhookWinEvent(_titleHook);
                _titleHook = nint.Zero;
            }
            _winEventDelegate = null;
            _hookThreadId = 0;
            IsHookActive = false;
        }
    }

    private void OnWinEvent(
        nint hWinEventHook,
        uint eventType,
        nint hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        bool isForegroundEvent = eventType == NativeMethods.EventSystemForeground;
        if (!isForegroundEvent)
        {
            // Only listen to top-level window title changes for the currently active foreground window
            if (idObject != NativeMethods.ObjidWindow || idChild != NativeMethods.ChildIdSelf)
            {
                return;
            }
            if (hwnd != NativeMethods.GetForegroundWindow())
            {
                return;
            }
        }

        // Coalesce rapid bursts (<35ms) except explicit foreground switch
        long nowTicks = Environment.TickCount64;
        long prev = Interlocked.Read(ref _lastSignalTicks);
        if (!isForegroundEvent && nowTicks - prev < 35)
        {
            return;
        }
        Interlocked.Exchange(ref _lastSignalTicks, nowTicks);

        WindowChanged?.Invoke(this, new WindowHookEventArgs
        {
            WindowHandle = hwnd,
            IsTitleChangeOnly = !isForegroundEvent
        });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
