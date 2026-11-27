using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ChronoRule.App.Views;

public partial class ToastNotificationWindow : Window
{
    private readonly DispatcherTimer _autoCloseTimer;

    public ToastNotificationWindow(string title, string message)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;

        bool effectsEnabled = System.Windows.Application.Current?.Resources["EffectsEnabled"] is bool enabled && enabled;
        if (effectsEnabled)
        {
            Opacity = 0;
        }

        Loaded += (_, _) =>
        {
            var workArea = SystemParameters.WorkArea;
            Left = workArea.Right - ActualWidth - 12;
            Top = workArea.Bottom - ActualHeight - 12;

            if (effectsEnabled)
            {
                BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            }
        };

        _autoCloseTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseTimer.Stop();
            Close();
        };
        _autoCloseTimer.Start();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        _autoCloseTimer.Stop();
        Close();
    }
}
