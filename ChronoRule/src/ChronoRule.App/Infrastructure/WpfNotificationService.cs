using ChronoRule.App.Views;
using ChronoRule.Core.Interfaces;

namespace ChronoRule.App.Infrastructure;

public sealed class WpfNotificationService : INotificationService
{
    private readonly TrayIconService _trayIconService;
    private readonly IAppLogger _logger;

    public WpfNotificationService(TrayIconService trayIconService, IAppLogger logger)
    {
        _trayIconService = trayIconService;
        _logger = logger;
    }

    public void ShowNotification(string title, string message)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        app.Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var toast = new ToastNotificationWindow(title, message);
                toast.Show();
            }
            catch (Exception ex)
            {
                _logger.Warning(nameof(WpfNotificationService), $"Fallback a BalloonTip tras error en toast WPF: {ex.Message}");
                _trayIconService.ShowBalloonTip(title, message);
            }
        });
    }
}
