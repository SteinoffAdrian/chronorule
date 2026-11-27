using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;
using Forms = System.Windows.Forms;

namespace ChronoRule.App.Infrastructure;

public sealed class Win32SystemControlService : ISystemControlService
{
    private const string HostsMarkerStart = "# >>> ChronoRule-TempBlock-Start";
    private const string HostsMarkerEnd = "# <<< ChronoRule-TempBlock-End";

    private static readonly Guid PowerBalanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid PowerHighPerf = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");

    private static readonly nint HwndTopMost = new(-1);
    private static readonly nint HwndNoTopMost = new(-2);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const int GwlExStyle = -20;
    private const long WsExTopmost = 0x00000008L;

    private readonly ISettingsService _settingsService;
    private readonly IAppLogger _logger;

    public Win32SystemControlService(ISettingsService settingsService, IAppLogger logger)
    {
        _settingsService = settingsService;
        _logger = logger;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public nuint dwExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUT
    {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public KEYBDINPUT ki;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern uint PowerSetActiveScheme(nint UserRootPowerKey, ref Guid SchemeGuid);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint GetWindowLongPtrW(nint hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    // CoreAudio COM interop for master volume & mute
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int NotImpl1();
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, nint pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(nint pNotify);
        int UnregisterControlChangeNotify(nint pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    public bool SetSystemVolume(int percent, bool mute)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out var device) != 0 || device is null)
            {
                return false;
            }

            var iid = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, nint.Zero, out var volObj) != 0 || volObj is not IAudioEndpointVolume endpoint)
            {
                return false;
            }

            var ctx = Guid.Empty;
            endpoint.SetMute(mute, ref ctx);
            if (!mute)
            {
                float scalar = Math.Clamp(percent, 0, 100) / 100f;
                endpoint.SetMasterVolumeLevelScalar(scalar, ref ctx);
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(Win32SystemControlService), $"Error ajustando volumen del sistema: {ex.Message}");
            return false;
        }
    }

    public bool SetScreenBrightness(int percent)
    {
        if (!OperatingSystem.IsWindows()) return false;
        int clamped = Math.Clamp(percent, 0, 100);
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell",
                Arguments = $"-NoProfile -NonInteractive -WindowStyle Hidden -Command \"(Get-CimInstance -Namespace root/WMI -ClassName WmiMonitorBrightnessMethods | Select-Object -First 1) | Invoke-CimMethod -MethodName WmiSetBrightness -Arguments @{{Timeout=1;Brightness={clamped}}}\"",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            proc.WaitForExit(3500);
            return proc.ExitCode == 0;
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(Win32SystemControlService), $"No se pudo ajustar el brillo: {ex.Message}");
            return false;
        }
    }

    public bool LockWorkstation()
    {
        return OperatingSystem.IsWindows() && LockWorkStation();
    }

    public bool SuspendSystem()
    {
        return OperatingSystem.IsWindows() && SetSuspendState(false, false, false);
    }

    public bool SetPowerPlan(PowerPlanMode plan)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var guid = plan switch
        {
            PowerPlanMode.HighPerformance => PowerHighPerf,
            PowerPlanMode.PowerSaver => PowerSaver,
            _ => PowerBalanced
        };

        try
        {
            return PowerSetActiveScheme(nint.Zero, ref guid) == 0;
        }
        catch
        {
            return false;
        }
    }

    public bool SetFocusAssist(bool enabled)
    {
        try
        {
            var updated = _settingsService.Current.Clone();
            updated.FocusAssistEnabled = enabled;
            _settingsService.SaveAsync(updated).GetAwaiter().GetResult();

            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Notifications\Settings");
                key?.SetValue("NOC_GLOBAL_SETTING_TOASTS_ENABLED", enabled ? 0 : 1, Microsoft.Win32.RegistryValueKind.DWord);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public bool SwitchVirtualDesktop(VirtualDesktopDirection direction)
    {
        if (!OperatingSystem.IsWindows()) return false;
        const ushort vkLwin = 0x5B;
        const ushort vkLctrl = 0xA2;
        const ushort vkLeft = 0x25;
        const ushort vkRight = 0x27;
        const uint keyUp = 0x0002;

        ushort arrow = direction == VirtualDesktopDirection.Next ? vkRight : vkLeft;
        var inputs = new[]
        {
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vkLwin } },
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vkLctrl } },
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = arrow } },
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = arrow, dwFlags = keyUp } },
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vkLctrl, dwFlags = keyUp } },
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = vkLwin, dwFlags = keyUp } }
        };

        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>()) > 0;
    }

    public int ArrangeWindowsGrid(IReadOnlyList<OpenWindowInfo> windows)
    {
        if (!OperatingSystem.IsWindows() || windows.Count == 0) return 0;

        var screen = Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens.FirstOrDefault();
        if (screen is null) return 0;

        var area = screen.WorkingArea;
        var valid = windows.Where(w => w.WindowHandle != nint.Zero).Take(6).ToList();
        if (valid.Count == 0) return 0;

        int cols = valid.Count <= 1 ? 1 : (valid.Count <= 4 ? 2 : 3);
        int rows = (int)Math.Ceiling(valid.Count / (double)cols);
        int cellW = area.Width / cols;
        int cellH = area.Height / rows;

        int arranged = 0;
        for (int i = 0; i < valid.Count; i++)
        {
            int col = i % cols;
            int row = i / cols;
            int x = area.Left + col * cellW;
            int y = area.Top + row * cellH;
            if (SetWindowPos(valid[i].WindowHandle, nint.Zero, x, y, cellW, cellH, SwpNoZOrder | SwpNoActivate))
            {
                arranged++;
            }
        }
        return arranged;
    }

    public bool MoveWindowToMonitor(nint hwnd, int targetMonitorIndex)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero) return false;
        var screens = Forms.Screen.AllScreens;
        if (screens.Length == 0) return false;

        int idx = Math.Clamp(targetMonitorIndex - 1, 0, screens.Length - 1);
        var targetArea = screens[idx].WorkingArea;
        var current = GetWindowBounds(hwnd);

        int width = current is not null ? Math.Min(current.Width, targetArea.Width) : (int)(targetArea.Width * 0.75);
        int height = current is not null ? Math.Min(current.Height, targetArea.Height) : (int)(targetArea.Height * 0.75);
        int x = targetArea.Left + Math.Max(0, (targetArea.Width - width) / 2);
        int y = targetArea.Top + Math.Max(0, (targetArea.Height - height) / 2);

        return SetWindowPos(hwnd, nint.Zero, x, y, width, height, SwpNoZOrder | SwpNoActivate);
    }

    public bool SetWindowAlwaysOnTop(nint hwnd, bool enable)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero) return false;
        var insertAfter = enable ? HwndTopMost : HwndNoTopMost;
        return SetWindowPos(hwnd, insertAfter, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public bool IsWindowAlwaysOnTop(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero) return false;
        long exStyle = GetWindowLongPtrW(hwnd, GwlExStyle).ToInt64();
        return (exStyle & WsExTopmost) != 0;
    }

    public WindowRect? ResizeWindowByProfile(nint hwnd, WindowLayoutPreset preset)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero) return null;

        var screen = Forms.Screen.FromHandle(hwnd) ?? Forms.Screen.PrimaryScreen;
        if (screen is null) return null;

        var area = screen.WorkingArea;
        WindowRect rect = preset switch
        {
            WindowLayoutPreset.LeftHalf => new(area.Left, area.Top, area.Width / 2, area.Height),
            WindowLayoutPreset.RightHalf => new(area.Left + area.Width / 2, area.Top, area.Width / 2, area.Height),
            WindowLayoutPreset.TopHalf => new(area.Left, area.Top, area.Width, area.Height / 2),
            WindowLayoutPreset.BottomHalf => new(area.Left, area.Top + area.Height / 2, area.Width, area.Height / 2),
            WindowLayoutPreset.CompactCorner => new(area.Right - area.Width / 3, area.Bottom - area.Height / 2, area.Width / 3, area.Height / 2),
            _ => new(area.Left + (int)(area.Width * 0.1), area.Top + (int)(area.Height * 0.08), (int)(area.Width * 0.8), (int)(area.Height * 0.84))
        };

        return SetWindowBounds(hwnd, rect) ? rect : null;
    }

    public WindowRect? GetWindowBounds(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero) return null;
        if (!GetWindowRect(hwnd, out var rc)) return null;
        return new WindowRect(rc.Left, rc.Top, Math.Max(100, rc.Right - rc.Left), Math.Max(80, rc.Bottom - rc.Top));
    }

    public bool SetWindowBounds(nint hwnd, WindowRect rect)
    {
        if (!OperatingSystem.IsWindows() || hwnd == nint.Zero) return false;
        return SetWindowPos(hwnd, nint.Zero, rect.Left, rect.Top, rect.Width, rect.Height, SwpNoZOrder | SwpNoActivate);
    }

    public (bool Success, string Message) ManageVpn(string vpnName, bool disconnect)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, "VPN solo disponible en Windows.");
        }

        try
        {
            var args = disconnect ? $"\"{vpnName.Trim()}\" /disconnect" : $"\"{vpnName.Trim()}\"";
            var psi = new ProcessStartInfo
            {
                FileName = "rasdial.exe",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p is null) return (false, "No se pudo iniciar rasdial.");
            string stdout = p.StandardOutput.ReadToEnd();
            p.WaitForExit(12000);
            return p.ExitCode == 0
                ? (true, string.IsNullOrWhiteSpace(stdout) ? $"VPN '{vpnName}' OK." : stdout.Trim())
                : (false, string.IsNullOrWhiteSpace(stdout) ? $"rasdial código {p.ExitCode}" : stdout.Trim());
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (bool Success, string Message) SetBlockedDomains(IEnumerable<string> domains, NetworkBlockAction action)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, "Bloqueo por archivo hosts solo disponible en Windows.");
        }

        var domainList = domains
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct()
            .ToList();

        var hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
        try
        {
            var existingLines = File.Exists(hostsPath) ? File.ReadAllLines(hostsPath).ToList() : new List<string>();
            var filtered = new List<string>();
            bool insideBlock = false;

            foreach (var line in existingLines)
            {
                if (line.TrimStart().StartsWith(HostsMarkerStart, StringComparison.Ordinal))
                {
                    insideBlock = true;
                    continue;
                }
                if (line.TrimStart().StartsWith(HostsMarkerEnd, StringComparison.Ordinal))
                {
                    insideBlock = false;
                    continue;
                }
                if (!insideBlock)
                {
                    filtered.Add(line);
                }
            }

            if (action == NetworkBlockAction.Block && domainList.Count > 0)
            {
                filtered.Add(HostsMarkerStart);
                foreach (var dom in domainList)
                {
                    filtered.Add($"127.0.0.1 {dom}");
                    filtered.Add($"::1 {dom}");
                }
                filtered.Add(HostsMarkerEnd);
            }

            File.WriteAllLines(hostsPath, filtered);
            return (true, action == NetworkBlockAction.Block
                ? $"Dominios bloqueados en hosts ({domainList.Count}): {string.Join(", ", domainList)}"
                : "Bloqueo temporal de dominios levantado.");
        }
        catch (UnauthorizedAccessException)
        {
            return (false, "Se requieren permisos de Administrador para modificar el archivo hosts de Windows.");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public (bool Success, string? FilePath, string Message) CaptureWindowScreenshot(nint? targetHwnd, string destinationDir)
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, null, "Captura de pantalla disponible solo en Windows.");
        }

        try
        {
            Directory.CreateDirectory(destinationDir);
            Drawing.Rectangle bounds;
            if (targetHwnd.HasValue && targetHwnd.Value != nint.Zero && GetWindowRect(targetHwnd.Value, out var rc))
            {
                bounds = Drawing.Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
            }
            else
            {
                bounds = (Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0]).Bounds;
            }

            if (bounds.Width <= 10 || bounds.Height <= 10)
            {
                bounds = (Forms.Screen.PrimaryScreen ?? Forms.Screen.AllScreens[0]).Bounds;
            }

            using var bmp = new Drawing.Bitmap(bounds.Width, bounds.Height);
            using (var g = Drawing.Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(bounds.Location, Drawing.Point.Empty, bounds.Size);
            }

            var fileName = $"captura-{DateTime.Now:yyyyMMdd-HHmmss}.png";
            var fullPath = Path.Combine(destinationDir, fileName);
            bmp.Save(fullPath, Imaging.ImageFormat.Png);
            return (true, fullPath, $"Captura guardada en {fileName}");
        }
        catch (Exception ex)
        {
            return (false, null, ex.Message);
        }
    }
}
