using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.Core.Infrastructure;

public sealed class Win32WindowDetector : IWindowDetector, IWindowControlService, IPowerStatusProvider
{
    private readonly IAppLogger _logger;
    private readonly ConcurrentDictionary<string, string> _displayNameCache = new(StringComparer.OrdinalIgnoreCase);

    public Win32WindowDetector(IAppLogger logger)
    {
        _logger = logger;
    }

    public SystemPowerState GetPowerState()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new SystemPowerState(false, -1);
        }

        try
        {
            if (NativeMethods.GetSystemPowerStatus(out var status))
            {
                bool onBattery = status.ACLineStatus == 0;
                int percent = status.BatteryLifePercent <= 100 ? status.BatteryLifePercent : -1;
                return new SystemPowerState(onBattery, percent);
            }
        }
        catch
        {
        }

        return new SystemPowerState(false, -1);
    }

    public ForegroundWindowInfo? GetForegroundWindowInfo()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == nint.Zero)
        {
            return null;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return null;
        }

        var windowTitle = ReadWindowTitle(hwnd);
        var processName = string.Empty;
        var executablePath = string.Empty;
        var isRestricted = false;

        try
        {
            using var process = Process.GetProcessById((int)pid);
            processName = process.ProcessName;
            executablePath = TryGetExecutablePath(pid, process, out isRestricted);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(Win32WindowDetector), $"Error inspeccionando proceso PID {pid}: {ex.Message}");
            isRestricted = true;
        }

        if (string.IsNullOrWhiteSpace(processName))
        {
            return null;
        }

        var displayName = ResolveApplicationDisplayName(processName, executablePath);
        var tabId = TabIdentityService.ComputeTabUniqueId(processName, windowTitle);

        return new ForegroundWindowInfo
        {
            WindowHandle = hwnd,
            ProcessId = (int)pid,
            ProcessName = processName,
            ApplicationName = displayName,
            ExecutablePath = executablePath,
            WindowTitle = windowTitle,
            TabUniqueId = tabId,
            IsElevatedOrRestricted = isRestricted
        };
    }

    public IReadOnlyList<OpenWindowInfo> GetOpenWindows()
    {
        var windows = new List<OpenWindowInfo>();
        var pidMap = BuildPidLookupFast();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            try
            {
                if (!NativeMethods.IsWindowVisible(hwnd))
                {
                    return true;
                }

                var title = ReadWindowTitle(hwnd);
                if (string.IsNullOrWhiteSpace(title))
                {
                    return true;
                }

                _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid == 0 || !pidMap.TryGetValue((int)pid, out var procInfo))
                {
                    return true;
                }

                var tabId = TabIdentityService.ComputeTabUniqueId(procInfo.ProcessName, title);
                windows.Add(new OpenWindowInfo
                {
                    WindowHandle = hwnd,
                    ProcessId = (int)pid,
                    ProcessName = procInfo.ProcessName,
                    ApplicationName = procInfo.DisplayName,
                    WindowTitle = title,
                    TabUniqueId = tabId
                });
            }
            catch
            {
            }
            return true;
        }, nint.Zero);

        return windows;
    }

    public bool FocusWindow(nint windowHandle)
    {
        if (windowHandle == nint.Zero || !NativeMethods.IsWindowVisible(windowHandle))
        {
            return false;
        }

        if (NativeMethods.IsIconic(windowHandle))
        {
            NativeMethods.ShowWindow(windowHandle, NativeMethods.SwRestore);
        }
        else
        {
            NativeMethods.ShowWindow(windowHandle, NativeMethods.SwShow);
        }

        return NativeMethods.SetForegroundWindow(windowHandle);
    }

    public bool MinimizeWindow(nint windowHandle)
    {
        if (windowHandle == nint.Zero)
        {
            return false;
        }
        return NativeMethods.ShowWindow(windowHandle, NativeMethods.SwMinimize);
    }

    public bool MaximizeWindow(nint windowHandle)
    {
        if (windowHandle == nint.Zero)
        {
            return false;
        }
        return NativeMethods.ShowWindow(windowHandle, NativeMethods.SwMaximize);
    }

    public bool RestoreWindow(nint windowHandle)
    {
        if (windowHandle == nint.Zero)
        {
            return false;
        }
        return NativeMethods.ShowWindow(windowHandle, NativeMethods.SwRestore);
    }

    public bool IsWindowMinimized(nint windowHandle)
    {
        if (windowHandle == nint.Zero)
        {
            return false;
        }
        return NativeMethods.IsIconic(windowHandle);
    }

    public bool CloseWindow(nint windowHandle)
    {
        if (windowHandle == nint.Zero)
        {
            return false;
        }
        return NativeMethods.PostMessageW(windowHandle, NativeMethods.WmClose, nint.Zero, nint.Zero);
    }

    public IReadOnlyCollection<string> GetRunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (OperatingSystem.IsWindows())
        {
            nint snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.Th32csSnapProcess, 0);
            if (snapshot != nint.Zero && snapshot != new nint(-1))
            {
                try
                {
                    var entry = new NativeMethods.PROCESSENTRY32W
                    {
                        dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>()
                    };

                    if (NativeMethods.Process32FirstW(snapshot, ref entry))
                    {
                        do
                        {
                            var procName = NormalizeProcessName(entry.szExeFile);
                            if (!string.IsNullOrWhiteSpace(procName))
                            {
                                names.Add(procName);
                            }
                        }
                        while (NativeMethods.Process32NextW(snapshot, ref entry));
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(snapshot);
                }

                return names;
            }
        }

        var processes = Process.GetProcesses();
        foreach (var proc in processes)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                {
                    names.Add(proc.ProcessName);
                }
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }
        return names;
    }

    private Dictionary<int, (string ProcessName, string DisplayName)> BuildPidLookupFast()
    {
        var map = new Dictionary<int, (string, string)>();

        if (OperatingSystem.IsWindows())
        {
            nint snapshot = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.Th32csSnapProcess, 0);
            if (snapshot != nint.Zero && snapshot != new nint(-1))
            {
                try
                {
                    var entry = new NativeMethods.PROCESSENTRY32W
                    {
                        dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>()
                    };

                    if (NativeMethods.Process32FirstW(snapshot, ref entry))
                    {
                        do
                        {
                            var procName = NormalizeProcessName(entry.szExeFile);
                            if (!string.IsNullOrWhiteSpace(procName))
                            {
                                map[(int)entry.th32ProcessID] = (procName, FormatFriendlyProcessName(procName));
                            }
                        }
                        while (NativeMethods.Process32NextW(snapshot, ref entry));
                    }
                }
                finally
                {
                    NativeMethods.CloseHandle(snapshot);
                }

                return map;
            }
        }

        var processes = Process.GetProcesses();
        foreach (var proc in processes)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                {
                    map[proc.Id] = (proc.ProcessName, FormatFriendlyProcessName(proc.ProcessName));
                }
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }
        return map;
    }

    public bool IsProcessRunning(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        var normalized = NormalizeProcessName(processName);
        var processes = Process.GetProcessesByName(normalized);
        try
        {
            return processes.Length > 0;
        }
        finally
        {
            foreach (var p in processes)
            {
                p.Dispose();
            }
        }
    }

    private static string NormalizeProcessName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }
        var trimmed = name.Trim();
        return trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFileNameWithoutExtension(trimmed)
            : trimmed;
    }

    private static string ReadWindowTitle(nint hwnd)
    {
        int length = NativeMethods.GetWindowTextLengthW(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(length + 1);
        _ = NativeMethods.GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    private static string TryGetExecutablePath(uint pid, Process process, out bool isRestricted)
    {
        isRestricted = false;
        nint hProcess = NativeMethods.OpenProcess(NativeMethods.ProcessQueryLimitedInformation, false, pid);
        if (hProcess != nint.Zero)
        {
            try
            {
                var buffer = new StringBuilder(1024);
                int capacity = buffer.Capacity;
                if (NativeMethods.QueryFullProcessImageNameW(hProcess, 0, buffer, ref capacity))
                {
                    return buffer.ToString();
                }
            }
            finally
            {
                NativeMethods.CloseHandle(hProcess);
            }
        }
        else
        {
            isRestricted = true;
        }

        try
        {
            return process.MainModule?.FileName ?? string.Empty;
        }
        catch
        {
            isRestricted = true;
            return string.Empty;
        }
    }

    private string ResolveApplicationDisplayName(string processName, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return FormatFriendlyProcessName(processName);
        }

        return _displayNameCache.GetOrAdd(executablePath, path =>
        {
            try
            {
                if (File.Exists(path))
                {
                    var info = FileVersionInfo.GetVersionInfo(path);
                    if (!string.IsNullOrWhiteSpace(info.FileDescription))
                    {
                        return info.FileDescription.Trim();
                    }
                    if (!string.IsNullOrWhiteSpace(info.ProductName))
                    {
                        return info.ProductName.Trim();
                    }
                }
            }
            catch
            {
            }

            return FormatFriendlyProcessName(processName);
        });
    }

    private static string FormatFriendlyProcessName(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return Localization.LocalizationManager.Get("Common_Unknown");
        }
        return char.ToUpperInvariant(processName[0]) + processName[1..];
    }
}
