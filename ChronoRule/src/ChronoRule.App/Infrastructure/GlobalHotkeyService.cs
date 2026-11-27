using System.Windows.Input;
using System.Windows.Interop;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.App.Infrastructure;

public sealed class GlobalHotkeyService : IDisposable
{
    private const int PanicHotkeyId = 0x7A01;
    private const int CommandPaletteHotkeyId = 0x7A02;
    private const int GuestModeHotkeyId = 0x7A03;
    private const int CycleProfileHotkeyId = 0x7A04;
    private const int ToggleAutomationHotkeyId = 0x7A05;

    private readonly IAppLogger _logger;
    private readonly List<int> _registeredIds = new();
    private nint _hwnd;
    private HwndSource? _hwndSource;
    private bool _disposed;

    public IReadOnlyList<string> LastRegistrationWarnings { get; private set; } = Array.Empty<string>();

    public event EventHandler? PanicHotkeyPressed;
    public event EventHandler? CommandPaletteHotkeyPressed;
    public event EventHandler? GuestModeHotkeyPressed;
    public event EventHandler? CycleProfileHotkeyPressed;
    public event EventHandler? ToggleAutomationHotkeyPressed;

    public GlobalHotkeyService(IAppLogger logger)
    {
        _logger = logger;
    }

    public void AttachToWindow(System.Windows.Window window, AppSettings settings)
    {
        var helper = new WindowInteropHelper(window);
        _hwnd = helper.EnsureHandle();
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
        ApplySettings(settings);
    }

    public bool ApplySettings(AppSettings settings)
    {
        Unregister();

        var warnings = new List<string>();
        if (_hwnd == nint.Zero)
        {
            LastRegistrationWarnings = warnings;
            return true;
        }

        bool allOk = true;
        allOk &= TryRegisterSlot(PanicHotkeyId, "Panic", settings.PanicHotkeyEnabled, settings.PanicHotkeyModifiers, settings.PanicHotkeyKey, warnings);
        allOk &= TryRegisterSlot(CommandPaletteHotkeyId, "CommandPalette", settings.CommandPaletteHotkeyEnabled, settings.CommandPaletteHotkeyModifiers, settings.CommandPaletteHotkeyKey, warnings);
        allOk &= TryRegisterSlot(GuestModeHotkeyId, "GuestMode", settings.GuestModeHotkeyEnabled, settings.GuestModeHotkeyModifiers, settings.GuestModeHotkeyKey, warnings);
        allOk &= TryRegisterSlot(CycleProfileHotkeyId, "CycleProfile", settings.CycleProfileHotkeyEnabled, settings.CycleProfileHotkeyModifiers, settings.CycleProfileHotkeyKey, warnings);
        allOk &= TryRegisterSlot(ToggleAutomationHotkeyId, "ToggleAutomation", settings.ToggleAutomationHotkeyEnabled, settings.ToggleAutomationHotkeyModifiers, settings.ToggleAutomationHotkeyKey, warnings);

        LastRegistrationWarnings = warnings;
        return allOk;
    }

    private bool TryRegisterSlot(
        int id,
        string slotName,
        bool enabled,
        string? rawModifiers,
        string? rawKey,
        List<string> warnings)
    {
        if (!enabled) return true;

        uint modifiers = ParseModifiers(rawModifiers) | NativeMethods.ModNoRepeat;
        uint vk = ParseVirtualKey(rawKey);
        if (vk == 0)
        {
            var msg = $"{slotName}: {rawModifiers}+{rawKey}";
            warnings.Add(msg);
            _logger.Warning(nameof(GlobalHotkeyService), $"Tecla inválida para atajo global {msg}.");
            return false;
        }

        bool registered = NativeMethods.RegisterHotKey(_hwnd, id, modifiers, vk);
        if (!registered)
        {
            var msg = $"{slotName}: {rawModifiers}+{rawKey}";
            warnings.Add(msg);
            _logger.Warning(nameof(GlobalHotkeyService), $"No se pudo registrar el atajo global '{msg}'. Puede estar en uso por otra app.");
            return false;
        }

        _registeredIds.Add(id);
        _logger.Info(nameof(GlobalHotkeyService), $"Atajo global '{slotName}' registrado: {rawModifiers}+{rawKey}");
        return true;
    }

    public void Unregister()
    {
        if (_hwnd == nint.Zero)
        {
            _registeredIds.Clear();
            return;
        }

        foreach (int id in _registeredIds)
        {
            NativeMethods.UnregisterHotKey(_hwnd, id);
        }
        _registeredIds.Clear();
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmHotkey)
        {
            int id = wParam.ToInt32();
            switch (id)
            {
                case PanicHotkeyId:
                    handled = true;
                    PanicHotkeyPressed?.Invoke(this, EventArgs.Empty);
                    break;
                case CommandPaletteHotkeyId:
                    handled = true;
                    CommandPaletteHotkeyPressed?.Invoke(this, EventArgs.Empty);
                    break;
                case GuestModeHotkeyId:
                    handled = true;
                    GuestModeHotkeyPressed?.Invoke(this, EventArgs.Empty);
                    break;
                case CycleProfileHotkeyId:
                    handled = true;
                    CycleProfileHotkeyPressed?.Invoke(this, EventArgs.Empty);
                    break;
                case ToggleAutomationHotkeyId:
                    handled = true;
                    ToggleAutomationHotkeyPressed?.Invoke(this, EventArgs.Empty);
                    break;
            }
        }
        return nint.Zero;
    }

    private static uint ParseModifiers(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return NativeMethods.ModControl | NativeMethods.ModAlt;
        }

        uint mods = 0;
        var tokens = raw.Split(new[] { '+', ',', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            if (token.Equals("Ctrl", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("Control", StringComparison.OrdinalIgnoreCase))
            {
                mods |= NativeMethods.ModControl;
            }
            else if (token.Equals("Alt", StringComparison.OrdinalIgnoreCase))
            {
                mods |= NativeMethods.ModAlt;
            }
            else if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase))
            {
                mods |= NativeMethods.ModShift;
            }
            else if (token.Equals("Win", StringComparison.OrdinalIgnoreCase))
            {
                mods |= NativeMethods.ModWin;
            }
        }

        return mods == 0 ? (NativeMethods.ModControl | NativeMethods.ModAlt) : mods;
    }

    private static uint ParseVirtualKey(string? keyText)
    {
        if (string.IsNullOrWhiteSpace(keyText))
        {
            return 0;
        }

        try
        {
            var converter = new KeyConverter();
            if (converter.ConvertFromInvariantString(keyText.Trim()) is Key parsed && parsed != Key.None)
            {
                return (uint)KeyInterop.VirtualKeyFromKey(parsed);
            }
        }
        catch
        {
        }

        return 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Unregister();
        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hwndSource = null;
        }
    }
}
