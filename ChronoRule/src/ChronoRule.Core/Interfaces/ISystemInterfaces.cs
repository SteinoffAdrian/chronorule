using ChronoRule.Core.Models;

namespace ChronoRule.Core.Interfaces;

public sealed class WindowHookEventArgs : EventArgs
{
    public nint WindowHandle { get; init; }
    public bool IsTitleChangeOnly { get; init; }
}

public interface IWindowEventSource : IDisposable
{
    bool IsHookActive { get; }
    event EventHandler<WindowHookEventArgs>? WindowChanged;
    void Start();
    void Stop();
}

public sealed record SystemPowerState(bool IsOnBattery, int BatteryPercent);

public interface IPowerStatusProvider
{
    SystemPowerState GetPowerState();
}

public interface IWindowDetector
{
    ForegroundWindowInfo? GetForegroundWindowInfo();
    IReadOnlyCollection<string> GetRunningProcessNames();
    bool IsProcessRunning(string processName);
    IReadOnlyList<OpenWindowInfo> GetOpenWindows();
}

public interface IWindowControlService
{
    bool FocusWindow(nint windowHandle);
    bool MinimizeWindow(nint windowHandle);
    bool MaximizeWindow(nint windowHandle);
    bool RestoreWindow(nint windowHandle);
    bool IsWindowMinimized(nint windowHandle);
    bool CloseWindow(nint windowHandle);
}

public interface IClipboardService
{
    void SetText(string text);
    bool TrySetText(string text);
    string? TryGetText();
}

public interface IIdleDetector
{
    TimeSpan GetIdleDuration();
}

public interface IStartupService
{
    bool IsStartupEnabled();
    void SetStartupEnabled(bool enabled);
}

public interface INotificationService
{
    void ShowNotification(string title, string message);
}

public interface IConfirmationService
{
    Task<bool> ConfirmAsync(string title, string message, ConfirmationRiskLevel riskLevel);
}

public interface IAppLogger
{
    void Info(string source, string message);
    void Warning(string source, string message);
    void Error(string source, string message, Exception? ex = null);
    IReadOnlyList<string> GetRecentEntries(int count = 200);
    IReadOnlyList<string> GetRecentErrors(int count = 20);
    int CleanupOldLogs(int retentionDays = 14);
    string LogDirectoryPath { get; }
}

public sealed record WifiStateChangedEventArgs(bool IsConnected, string? Ssid, string? PreviousSsid);
public sealed record MonitorChangedEventArgs(int MonitorCount, int PreviousCount);
public sealed record AudioDeviceChangedEventArgs(bool IsConnected, int OutputDeviceCount);
public sealed record SessionSwitchEventArgs(bool IsLocked);
public sealed record UsbDriveEventArgs(string DriveLetter, bool IsInserted);
public sealed record WatchedFileEventArgs(string FolderPath, string FilePath);
public sealed record MediaDeviceStateChangedEventArgs(MediaDeviceKind Kind, bool IsActive);

public sealed record SystemEnvironmentSnapshot(
    string? WifiSsid,
    bool IsWifiConnected,
    int MonitorCount,
    int AudioOutputCount,
    bool IsCameraActive,
    bool IsMicrophoneActive);

public interface ISystemEventSource : IDisposable
{
    event EventHandler<WifiStateChangedEventArgs>? WifiChanged;
    event EventHandler<SystemPowerState>? PowerChanged;
    event EventHandler<MonitorChangedEventArgs>? ExternalMonitorChanged;
    event EventHandler<AudioDeviceChangedEventArgs>? AudioDeviceChanged;
    event EventHandler<SessionSwitchEventArgs>? SessionLockChanged;
    event EventHandler<UsbDriveEventArgs>? UsbDriveChanged;
    event EventHandler<WatchedFileEventArgs>? WatchedFileCreated;
    event EventHandler<string>? ClipboardChanged;
    event EventHandler<MediaDeviceStateChangedEventArgs>? MediaUsageChanged;

    void Start(nint windowHandle);
    void Stop();
    void UpdateWatches(IEnumerable<string> watchedFolders, bool watchClipboard, bool watchMediaDevices);
    SystemEnvironmentSnapshot GetCurrentSnapshot();
}

public sealed record WindowRect(int Left, int Top, int Width, int Height);

public interface ISystemControlService
{
    bool SetSystemVolume(int percent, bool mute);
    bool SetScreenBrightness(int percent);
    bool LockWorkstation();
    bool SuspendSystem();
    bool SetPowerPlan(PowerPlanMode plan);
    bool SetFocusAssist(bool enabled);
    bool SwitchVirtualDesktop(VirtualDesktopDirection direction);
    int ArrangeWindowsGrid(IReadOnlyList<OpenWindowInfo> windows);
    bool MoveWindowToMonitor(nint hwnd, int targetMonitorIndex);
    bool SetWindowAlwaysOnTop(nint hwnd, bool enable);
    bool IsWindowAlwaysOnTop(nint hwnd);
    WindowRect? ResizeWindowByProfile(nint hwnd, WindowLayoutPreset preset);
    WindowRect? GetWindowBounds(nint hwnd);
    bool SetWindowBounds(nint hwnd, WindowRect rect);
    (bool Success, string Message) ManageVpn(string vpnName, bool disconnect);
    (bool Success, string Message) SetBlockedDomains(IEnumerable<string> domains, NetworkBlockAction action);
    (bool Success, string? FilePath, string Message) CaptureWindowScreenshot(nint? targetHwnd, string destinationDir);
}
