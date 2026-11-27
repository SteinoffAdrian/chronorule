using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Interop;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ChronoRule.App.Infrastructure;

public sealed class Win32SystemEventSource : ISystemEventSource
{
    private const int WmDeviceChange = 0x0219;
    private const int WmClipboardUpdate = 0x031D;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;

    private readonly IAppLogger _logger;
    private readonly IPowerStatusProvider _powerStatusProvider;
    private readonly object _sync = new();
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);

    private HwndSource? _hwndSource;
    private nint _hwnd;
    private bool _clipboardHooked;
    private bool _watchClipboard;
    private bool _watchMedia;
    private bool _started;
    private bool _disposed;

    private string? _lastWifiSsid;
    private bool _lastWifiConnected;
    private int _lastMonitorCount = 1;
    private int _lastAudioCount;
    private HashSet<string> _knownRemovableDrives = new(StringComparer.OrdinalIgnoreCase);
    private bool _lastCameraActive;
    private bool _lastMicActive;

    private CancellationTokenSource? _mediaLoopCts;

    public event EventHandler<WifiStateChangedEventArgs>? WifiChanged;
    public event EventHandler<SystemPowerState>? PowerChanged;
    public event EventHandler<MonitorChangedEventArgs>? ExternalMonitorChanged;
    public event EventHandler<AudioDeviceChangedEventArgs>? AudioDeviceChanged;
    public event EventHandler<SessionSwitchEventArgs>? SessionLockChanged;
    public event EventHandler<UsbDriveEventArgs>? UsbDriveChanged;
    public event EventHandler<WatchedFileEventArgs>? WatchedFileCreated;
    public event EventHandler<string>? ClipboardChanged;
    public event EventHandler<MediaDeviceStateChangedEventArgs>? MediaUsageChanged;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AddClipboardFormatListener(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveClipboardFormatListener(nint hwnd);

    [DllImport("winmm.dll")]
    private static extern uint waveOutGetNumDevs();

    public Win32SystemEventSource(IAppLogger logger, IPowerStatusProvider powerStatusProvider)
    {
        _logger = logger;
        _powerStatusProvider = powerStatusProvider;
    }

    public void Start(nint windowHandle)
    {
        if (_started || _disposed) return;
        _started = true;
        _hwnd = windowHandle;

        try
        {
            _lastMonitorCount = GetMonitorCountSafe();
            _lastAudioCount = GetAudioOutputCountSafe();
            _knownRemovableDrives = GetRemovableDriveNames();
            (_lastWifiConnected, _lastWifiSsid) = QueryCurrentWifiState();
            _lastCameraActive = IsRegistryMediaCategoryInUse("webcam");
            _lastMicActive = IsRegistryMediaCategoryInUse("microphone");

            SystemEvents.SessionSwitch += OnSystemSessionSwitch;
            SystemEvents.PowerModeChanged += OnSystemPowerModeChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkChanged;
            NetworkChange.NetworkAddressChanged += OnNetworkChanged;

            if (windowHandle != nint.Zero)
            {
                _hwndSource = HwndSource.FromHwnd(windowHandle);
                _hwndSource?.AddHook(WndProc);
                ApplyClipboardHook();
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(Win32SystemEventSource), $"Error inicializando listeners de eventos del sistema: {ex.Message}");
        }
    }

    public void Stop()
    {
        if (!_started) return;
        _started = false;

        try
        {
            SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
            SystemEvents.PowerModeChanged -= OnSystemPowerModeChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkChanged;
            NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        }
        catch
        {
        }

        if (_clipboardHooked && _hwnd != nint.Zero)
        {
            try { RemoveClipboardFormatListener(_hwnd); } catch { }
            _clipboardHooked = false;
        }

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }

        StopMediaWatcherLoop();
        ClearFolderWatchers();
    }

    public void UpdateWatches(IEnumerable<string> watchedFolders, bool watchClipboard, bool watchMediaDevices)
    {
        if (_disposed) return;

        _watchClipboard = watchClipboard;
        if (_started && _hwnd != nint.Zero)
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(ApplyClipboardHook);
        }

        SyncFolderWatchers(watchedFolders);

        if (watchMediaDevices && !_watchMedia)
        {
            _watchMedia = true;
            StartMediaWatcherLoop();
        }
        else if (!watchMediaDevices && _watchMedia)
        {
            _watchMedia = false;
            StopMediaWatcherLoop();
        }
    }

    public SystemEnvironmentSnapshot GetCurrentSnapshot()
    {
        var wifi = QueryCurrentWifiState();
        return new SystemEnvironmentSnapshot(
            WifiSsid: wifi.Ssid,
            IsWifiConnected: wifi.Connected,
            MonitorCount: GetMonitorCountSafe(),
            AudioOutputCount: GetAudioOutputCountSafe(),
            IsCameraActive: IsRegistryMediaCategoryInUse("webcam"),
            IsMicrophoneActive: IsRegistryMediaCategoryInUse("microphone"));
    }

    private void ApplyClipboardHook()
    {
        if (_hwnd == nint.Zero) return;

        if (_watchClipboard && !_clipboardHooked)
        {
            _clipboardHooked = AddClipboardFormatListener(_hwnd);
        }
        else if (!_watchClipboard && _clipboardHooked)
        {
            RemoveClipboardFormatListener(_hwnd);
            _clipboardHooked = false;
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WmClipboardUpdate && _watchClipboard)
        {
            try
            {
                var preview = System.Windows.Clipboard.ContainsText()
                    ? System.Windows.Clipboard.GetText()
                    : string.Empty;
                if (preview.Length > 300) preview = preview[..300];
                ClipboardChanged?.Invoke(this, preview);
            }
            catch
            {
            }
        }
        else if (msg == WmDeviceChange)
        {
            int code = wParam.ToInt32();
            if (code == DbtDeviceArrival || code == DbtDeviceRemoveComplete)
            {
                _ = Task.Run(InspectDeviceChanges);
            }
        }

        return nint.Zero;
    }

    private void InspectDeviceChanges()
    {
        try
        {
            var currentDrives = GetRemovableDriveNames();
            List<string> inserted;
            List<string> removed;
            int audioNow = GetAudioOutputCountSafe();
            int audioPrev;

            lock (_sync)
            {
                inserted = currentDrives.Except(_knownRemovableDrives, StringComparer.OrdinalIgnoreCase).ToList();
                removed = _knownRemovableDrives.Except(currentDrives, StringComparer.OrdinalIgnoreCase).ToList();
                _knownRemovableDrives = currentDrives;

                audioPrev = _lastAudioCount;
                _lastAudioCount = audioNow;
            }

            foreach (var d in inserted)
            {
                UsbDriveChanged?.Invoke(this, new UsbDriveEventArgs(d, IsInserted: true));
            }
            foreach (var d in removed)
            {
                UsbDriveChanged?.Invoke(this, new UsbDriveEventArgs(d, IsInserted: false));
            }

            if (audioNow != audioPrev)
            {
                AudioDeviceChanged?.Invoke(this, new AudioDeviceChangedEventArgs(audioNow > audioPrev, audioNow));
            }
        }
        catch
        {
        }
    }

    private void OnSystemSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock)
        {
            SessionLockChanged?.Invoke(this, new SessionSwitchEventArgs(IsLocked: true));
        }
        else if (e.Reason == SessionSwitchReason.SessionUnlock)
        {
            SessionLockChanged?.Invoke(this, new SessionSwitchEventArgs(IsLocked: false));
        }
    }

    private void OnSystemPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode is PowerModes.StatusChange or PowerModes.Resume)
        {
            var state = _powerStatusProvider.GetPowerState();
            PowerChanged?.Invoke(this, state);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        int now = GetMonitorCountSafe();
        int prev;
        lock (_sync)
        {
            prev = _lastMonitorCount;
            _lastMonitorCount = now;
        }

        if (now != prev)
        {
            ExternalMonitorChanged?.Invoke(this, new MonitorChangedEventArgs(now, prev));
        }
    }

    private void OnNetworkChanged(object? sender, EventArgs e)
    {
        _ = Task.Run(async () =>
        {
            await Task.Delay(650).ConfigureAwait(false);
            var (connected, ssid) = QueryCurrentWifiState();
            string? prevSsid;
            bool prevConnected;
            lock (_sync)
            {
                prevConnected = _lastWifiConnected;
                prevSsid = _lastWifiSsid;
                if (connected == prevConnected && string.Equals(ssid, prevSsid, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
                _lastWifiConnected = connected;
                _lastWifiSsid = ssid;
            }

            WifiChanged?.Invoke(this, new WifiStateChangedEventArgs(connected, ssid, prevSsid));
        });
    }

    private void SyncFolderWatchers(IEnumerable<string> folders)
    {
        var desired = folders
            .Where(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f))
            .Select(f => Path.GetFullPath(f.Trim()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        lock (_sync)
        {
            var toRemove = _watchers.Keys.Where(k => !desired.Contains(k)).ToList();
            foreach (var key in toRemove)
            {
                _watchers[key].EnableRaisingEvents = false;
                _watchers[key].Dispose();
                _watchers.Remove(key);
            }

            foreach (var dir in desired)
            {
                if (_watchers.ContainsKey(dir)) continue;

                try
                {
                    var fsw = new FileSystemWatcher(dir)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime,
                        EnableRaisingEvents = true
                    };
                    fsw.Created += (_, args) =>
                    {
                        if (!string.IsNullOrWhiteSpace(args.FullPath))
                        {
                            WatchedFileCreated?.Invoke(this, new WatchedFileEventArgs(dir, args.FullPath));
                        }
                    };
                    _watchers[dir] = fsw;
                }
                catch (Exception ex)
                {
                    _logger.Warning(nameof(Win32SystemEventSource), $"No se pudo vigilar carpeta '{dir}': {ex.Message}");
                }
            }
        }
    }

    private void ClearFolderWatchers()
    {
        lock (_sync)
        {
            foreach (var w in _watchers.Values)
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
            }
            _watchers.Clear();
        }
    }

    private void StartMediaWatcherLoop()
    {
        StopMediaWatcherLoop();
        var cts = new CancellationTokenSource();
        _mediaLoopCts = cts;
        var token = cts.Token;

        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            try
            {
                while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                {
                    bool cam = IsRegistryMediaCategoryInUse("webcam");
                    bool mic = IsRegistryMediaCategoryInUse("microphone");

                    bool camChanged = false;
                    bool micChanged = false;
                    lock (_sync)
                    {
                        if (cam != _lastCameraActive)
                        {
                            _lastCameraActive = cam;
                            camChanged = true;
                        }
                        if (mic != _lastMicActive)
                        {
                            _lastMicActive = mic;
                            micChanged = true;
                        }
                    }

                    if (camChanged)
                    {
                        MediaUsageChanged?.Invoke(this, new MediaDeviceStateChangedEventArgs(MediaDeviceKind.Camera, cam));
                    }
                    if (micChanged)
                    {
                        MediaUsageChanged?.Invoke(this, new MediaDeviceStateChangedEventArgs(MediaDeviceKind.Microphone, mic));
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }, token);
    }

    private void StopMediaWatcherLoop()
    {
        try { _mediaLoopCts?.Cancel(); } catch { }
        try { _mediaLoopCts?.Dispose(); } catch { }
        _mediaLoopCts = null;
    }

    private static int GetMonitorCountSafe()
    {
        try
        {
            return Forms.Screen.AllScreens.Length;
        }
        catch
        {
            return 1;
        }
    }

    private static int GetAudioOutputCountSafe()
    {
        if (!OperatingSystem.IsWindows()) return 0;
        try
        {
            return (int)waveOutGetNumDevs();
        }
        catch
        {
            return 0;
        }
    }

    private static HashSet<string> GetRemovableDriveNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType == DriveType.Removable && d.IsReady)
                {
                    set.Add(d.Name);
                }
            }
        }
        catch
        {
        }
        return set;
    }

    private static (bool Connected, string? Ssid) QueryCurrentWifiState()
    {
        if (!OperatingSystem.IsWindows()) return (false, null);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = "wlan show interfaces",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p is null) return (false, null);
            string output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(1500);

            var stateMatch = Regex.Match(output, @"^\s*(?:State|Estado)\s*:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            bool connected = stateMatch.Success &&
                             (stateMatch.Groups[1].Value.Contains("connected", StringComparison.OrdinalIgnoreCase) ||
                              stateMatch.Groups[1].Value.Contains("conectado", StringComparison.OrdinalIgnoreCase));
            var ssidMatch = Regex.Match(output, @"^\s*SSID\s*:\s*(.+)$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
            string? ssid = ssidMatch.Success ? ssidMatch.Groups[1].Value.Trim() : null;
            if (!connected) ssid = null;
            return (connected, ssid);
        }
        catch
        {
            return (false, null);
        }
    }

    private static bool IsRegistryMediaCategoryInUse(string category)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            string basePath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{category}";
            using var root = Registry.CurrentUser.OpenSubKey(basePath);
            if (root is null) return false;

            if (HasZeroStopTimestamp(root)) return true;

            using var nonPackaged = root.OpenSubKey("NonPackaged");
            if (nonPackaged is not null && HasZeroStopTimestamp(nonPackaged))
            {
                return true;
            }
        }
        catch
        {
        }
        return false;
    }

    private static bool HasZeroStopTimestamp(RegistryKey parent)
    {
        foreach (var subName in parent.GetSubKeyNames())
        {
            if (string.Equals(subName, "NonPackaged", StringComparison.OrdinalIgnoreCase)) continue;
            using var sub = parent.OpenSubKey(subName);
            if (sub is null) continue;
            var stopVal = sub.GetValue("LastUsedTimeStop");
            if (stopVal is long l && l == 0)
            {
                return true;
            }
        }
        return false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }
}
