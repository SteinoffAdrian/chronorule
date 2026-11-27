using System.Windows;
using System.Windows.Media.Animation;

namespace ChronoRule.App.Controls;

public partial class SkeletonLoader : System.Windows.Controls.UserControl
{
    private Storyboard? _pulseStoryboard;

    public SkeletonLoader()
    {
        InitializeComponent();
        Loaded += (_, _) => SyncAnimationState();
        IsVisibleChanged += (_, _) => SyncAnimationState();
        Unloaded += (_, _) => StopAnimation();
    }

    private void SyncAnimationState()
    {
        bool effectsEnabled = System.Windows.Application.Current?.Resources["EffectsEnabled"] is bool enabled && enabled;

        if (!IsVisible || !effectsEnabled)
        {
            StopAnimation();
            BarsRoot.Opacity = 0.72;
            return;
        }

        if (_pulseStoryboard is null)
        {
            var anim = new DoubleAnimation
            {
                From = 0.88,
                To = 0.42,
                Duration = TimeSpan.FromMilliseconds(950),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            };
            Storyboard.SetTarget(anim, BarsRoot);
            Storyboard.SetTargetProperty(anim, new PropertyPath(OpacityProperty));
            _pulseStoryboard = new Storyboard();
            _pulseStoryboard.Children.Add(anim);
        }

        _pulseStoryboard.Begin(this, true);
    }

    private void StopAnimation()
    {
        _pulseStoryboard?.Stop(this);
    }
}
