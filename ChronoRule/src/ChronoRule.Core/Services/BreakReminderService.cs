using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;

namespace ChronoRule.Core.Services;

public sealed class BreakReminderService : IDisposable
{
    private readonly IActivityMonitorService _monitorService;
    private readonly ISettingsService _settingsService;
    private readonly INotificationService _notificationService;
    private int _lastRemindedMinute;
    private bool _disposed;

    public BreakReminderService(
        IActivityMonitorService monitorService,
        ISettingsService settingsService,
        INotificationService notificationService)
    {
        _monitorService = monitorService;
        _settingsService = settingsService;
        _notificationService = notificationService;

        _monitorService.ContinuousActivityTick += OnContinuousActivityTick;
        _monitorService.IdleStateChanged += OnIdleStateChanged;
    }

    private void OnIdleStateChanged(object? sender, IdleTransitionEventArgs e)
    {
        if (!e.IsNowIdle)
        {
            _lastRemindedMinute = 0;
        }
    }

    private void OnContinuousActivityTick(object? sender, TimeSpan duration)
    {
        var settings = _settingsService.Current;
        if (!settings.EnableBreakReminder || !settings.EnableNotifications || settings.BreakReminderMinutes <= 0)
        {
            return;
        }

        int totalMinutes = (int)Math.Floor(duration.TotalMinutes);
        int interval = settings.BreakReminderMinutes;

        if (totalMinutes >= interval && totalMinutes - _lastRemindedMinute >= interval)
        {
            _lastRemindedMinute = totalMinutes;
            _notificationService.ShowNotification(
                LocalizationManager.Get("Break_NotifTitle"),
                LocalizationManager.Format("Break_NotifMessageFormat", totalMinutes));
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _monitorService.ContinuousActivityTick -= OnContinuousActivityTick;
        _monitorService.IdleStateChanged -= OnIdleStateChanged;
    }
}
