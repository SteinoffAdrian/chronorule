using System.ComponentModel;
using System.Windows;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.ViewModels;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;

namespace ChronoRule.App.Views;

public partial class MainWindow : Window
{
    private readonly ISettingsService _settingsService;
    private readonly Func<Task> _exitAction;
    private readonly GlobalHotkeyService? _hotkeyService;
    private bool _forceClose;

    public MainWindow(
        MainViewModel viewModel,
        ISettingsService settingsService,
        Func<Task> exitAction,
        GlobalHotkeyService? hotkeyService = null)
    {
        InitializeComponent();
        DataContext = viewModel;
        _settingsService = settingsService;
        _exitAction = exitAction;
        _hotkeyService = hotkeyService;

        Icon = IconGenerator.CreateWindowIcon();
        SourceInitialized += (_, _) => _hotkeyService?.AttachToWindow(this, _settingsService.Current);
    }

    public void ForceClose()
    {
        _forceClose = true;
        _hotkeyService?.Unregister();
        if (IsLoaded)
        {
            Close();
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!_forceClose && _settingsService.Current.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (!_forceClose)
        {
            if (_settingsService.Current.ConfirmBeforeExit)
            {
                var confirm = System.Windows.MessageBox.Show(
                    this,
                    LocalizationManager.Get("App_ConfirmExitMessage"),
                    LocalizationManager.Get("App_ConfirmExitTitle"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (confirm != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }

            e.Cancel = true;
            await _exitAction();
            return;
        }

        base.OnClosing(e);
    }
}
