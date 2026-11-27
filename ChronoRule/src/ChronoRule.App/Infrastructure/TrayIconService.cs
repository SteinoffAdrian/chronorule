using System.Runtime.InteropServices;
using ChronoRule.Core.Localization;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ChronoRule.App.Infrastructure;

public sealed class TrayIconService : IDisposable
{
    private Forms.NotifyIcon? _notifyIcon;
    private Forms.ToolStripMenuItem? _openItem;
    private Forms.ToolStripMenuItem? _contextProfileMenuItem;
    private Forms.ToolStripMenuItem? _monitoringMenuItem;
    private Forms.ToolStripMenuItem? _automationMenuItem;
    private Forms.ToolStripMenuItem? _guestModeMenuItem;
    private Forms.ToolStripMenuItem? _panicMenuItem;
    private Forms.ToolStripMenuItem? _exitItem;
    private Drawing.Icon? _currentIcon;
    private bool _lastMonitoringActive = true;
    private bool _lastAutomationActive = true;
    private bool _lastGuestMode;
    private bool _lastPanicPaused;
    private string _activeProfileName = "—";
    private bool _disposed;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    public void Initialize(
        Action openWindowAction,
        Func<Task> toggleMonitoringAction,
        Func<Task> toggleAutomationAction,
        Func<Task> exitAction,
        Func<Task>? toggleGuestModeAction = null,
        Func<Task>? togglePanicAction = null,
        Func<Task>? cycleContextProfileAction = null)
    {
        var menu = new Forms.ContextMenuStrip();

        _openItem = new Forms.ToolStripMenuItem(LocalizationManager.Get("Tray_Open"))
        {
            Font = new Drawing.Font(menu.Font, Drawing.FontStyle.Bold)
        };
        _openItem.Click += (_, _) => openWindowAction();

        _contextProfileMenuItem = new Forms.ToolStripMenuItem(LocalizationManager.Format("Tray_ContextProfileFormat", _activeProfileName));
        if (cycleContextProfileAction is not null)
        {
            _contextProfileMenuItem.Click += async (_, _) => await cycleContextProfileAction();
        }
        else
        {
            _contextProfileMenuItem.Enabled = false;
        }

        _monitoringMenuItem = new Forms.ToolStripMenuItem(LocalizationManager.Get("Tray_PauseMonitoring"));
        _monitoringMenuItem.Click += async (_, _) => await toggleMonitoringAction();

        _automationMenuItem = new Forms.ToolStripMenuItem(LocalizationManager.Get("Tray_PauseAutomation"));
        _automationMenuItem.Click += async (_, _) => await toggleAutomationAction();

        _guestModeMenuItem = new Forms.ToolStripMenuItem(LocalizationManager.Get("Tray_GuestModeOn"));
        if (toggleGuestModeAction is not null)
        {
            _guestModeMenuItem.Click += async (_, _) => await toggleGuestModeAction();
        }
        else
        {
            _guestModeMenuItem.Enabled = false;
        }

        _panicMenuItem = new Forms.ToolStripMenuItem(LocalizationManager.Get("Tray_PanicPause"))
        {
            ForeColor = Drawing.Color.DarkRed
        };
        if (togglePanicAction is not null)
        {
            _panicMenuItem.Click += async (_, _) => await togglePanicAction();
        }
        else
        {
            _panicMenuItem.Enabled = false;
        }

        _exitItem = new Forms.ToolStripMenuItem(LocalizationManager.Get("Tray_Exit"));
        _exitItem.Click += async (_, _) => await exitAction();

        menu.Items.Add(_openItem);
        menu.Items.Add(_contextProfileMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_monitoringMenuItem);
        menu.Items.Add(_automationMenuItem);
        menu.Items.Add(_guestModeMenuItem);
        menu.Items.Add(_panicMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_exitItem);

        _currentIcon = IconGenerator.CreateTrayIcon(true, true);
        _notifyIcon = new Forms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = "ChronoRule v.4",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => openWindowAction();
        LocalizationManager.LanguageChanged += OnLanguageChanged;
    }

    private void OnLanguageChanged(object? sender, Core.Models.AppLanguage e)
    {
        UpdateLocalizedTexts();
    }

    public void UpdateStates(
        bool monitoringActive,
        bool automationActive,
        bool guestModeActive = false,
        bool panicPaused = false,
        string? activeProfileName = null)
    {
        _lastMonitoringActive = monitoringActive;
        _lastAutomationActive = automationActive;
        _lastGuestMode = guestModeActive;
        _lastPanicPaused = panicPaused;
        if (!string.IsNullOrWhiteSpace(activeProfileName))
        {
            _activeProfileName = activeProfileName;
        }

        if (_notifyIcon is null) return;

        UpdateLocalizedTexts();

        bool effectiveMonitoring = monitoringActive && !guestModeActive;
        bool effectiveAutomation = automationActive && !panicPaused;
        var oldIcon = _currentIcon;
        _currentIcon = IconGenerator.CreateTrayIcon(effectiveMonitoring, effectiveAutomation);
        _notifyIcon.Icon = _currentIcon;

        if (oldIcon is not null)
        {
            nint handle = oldIcon.Handle;
            oldIcon.Dispose();
            DestroyIcon(handle);
        }
    }

    private void UpdateLocalizedTexts()
    {
        if (_notifyIcon is null) return;

        if (_openItem is not null)
        {
            _openItem.Text = LocalizationManager.Get("Tray_Open");
        }

        if (_contextProfileMenuItem is not null)
        {
            _contextProfileMenuItem.Text = LocalizationManager.Format("Tray_ContextProfileFormat", _activeProfileName);
        }

        if (_exitItem is not null)
        {
            _exitItem.Text = LocalizationManager.Get("Tray_Exit");
        }

        if (_monitoringMenuItem is not null)
        {
            _monitoringMenuItem.Text = _lastMonitoringActive
                ? LocalizationManager.Get("Tray_PauseMonitoring")
                : LocalizationManager.Get("Tray_ResumeMonitoring");
        }

        if (_automationMenuItem is not null)
        {
            _automationMenuItem.Text = _lastAutomationActive
                ? LocalizationManager.Get("Tray_PauseAutomation")
                : LocalizationManager.Get("Tray_ResumeAutomation");
        }

        if (_guestModeMenuItem is not null)
        {
            _guestModeMenuItem.Text = _lastGuestMode
                ? LocalizationManager.Get("Tray_GuestModeOff")
                : LocalizationManager.Get("Tray_GuestModeOn");
        }

        if (_panicMenuItem is not null)
        {
            _panicMenuItem.Text = _lastPanicPaused
                ? LocalizationManager.Get("Tray_PanicResume")
                : LocalizationManager.Get("Tray_PanicPause");
        }

        var guestFlag = _lastGuestMode ? " | INV" : string.Empty;
        var panicFlag = _lastPanicPaused ? " | PANICO" : string.Empty;
        var profFlag = string.IsNullOrWhiteSpace(_activeProfileName) || _activeProfileName == "—" ? string.Empty : $" | {_activeProfileName}";
        var summary = $"ChronoRule | Mon:{(_lastMonitoringActive ? "ON" : "OFF")} Reg:{(_lastAutomationActive && !_lastPanicPaused ? "ON" : "OFF")}{guestFlag}{panicFlag}{profFlag}";
        _notifyIcon.Text = summary.Length > 63 ? summary[..63] : summary;
    }

    public void ShowBalloonTip(string title, string message)
    {
        if (_notifyIcon is null) return;
        _notifyIcon.ShowBalloonTip(4000, title, message, Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        LocalizationManager.LanguageChanged -= OnLanguageChanged;

        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.ContextMenuStrip?.Dispose();
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }

        if (_currentIcon is not null)
        {
            nint handle = _currentIcon.Handle;
            _currentIcon.Dispose();
            DestroyIcon(handle);
            _currentIcon = null;
        }
    }
}
