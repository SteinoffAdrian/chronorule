using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ChronoRule.Core.Services;
using MediaBrush = System.Windows.Media.Brush;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace ChronoRule.App.Infrastructure;

public sealed class ContrastTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        string? hex = value switch
        {
            SolidColorBrush scb => ContrastHelper.ToHex(scb.Color.R, scb.Color.G, scb.Color.B),
            MediaColor c => ContrastHelper.ToHex(c.R, c.G, c.B),
            string s => s,
            _ => null
        };

        if (string.IsNullOrWhiteSpace(hex))
        {
            return new SolidColorBrush(MediaColor.FromRgb(248, 250, 252));
        }

        string fgHex = ContrastHelper.GetContrastingBlackOrWhiteHex(hex);
        var fgColor = (MediaColor)MediaColorConverter.ConvertFromString(fgHex);
        var brush = new SolidColorBrush(fgColor);
        brush.Freeze();
        return brush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Attached WPF behavior that inspects an element's effective background color and automatically flips
/// the foreground to a contrasting color whenever background and foreground have the same or similar luminance.
/// Prevents unreadable light-on-light or dark-on-dark text across dynamic theme transitions.
/// </summary>
public static class AdaptiveContrast
{
    public static readonly DependencyProperty AutoForegroundProperty = DependencyProperty.RegisterAttached(
        "AutoForeground",
        typeof(bool),
        typeof(AdaptiveContrast),
        new PropertyMetadata(false, OnAutoForegroundChanged));

    public static readonly DependencyProperty MinContrastRatioProperty = DependencyProperty.RegisterAttached(
        "MinContrastRatio",
        typeof(double),
        typeof(AdaptiveContrast),
        new PropertyMetadata(4.5, OnAutoForegroundChanged));

    private static readonly DependencyProperty IsUpdatingProperty = DependencyProperty.RegisterAttached(
        "IsUpdating",
        typeof(bool),
        typeof(AdaptiveContrast),
        new PropertyMetadata(false));

    private static readonly DependencyProperty IsHookedProperty = DependencyProperty.RegisterAttached(
        "IsHooked",
        typeof(bool),
        typeof(AdaptiveContrast),
        new PropertyMetadata(false));

    public static bool GetAutoForeground(DependencyObject obj) => (bool)obj.GetValue(AutoForegroundProperty);
    public static void SetAutoForeground(DependencyObject obj, bool value) => obj.SetValue(AutoForegroundProperty, value);

    public static double GetMinContrastRatio(DependencyObject obj) => (double)obj.GetValue(MinContrastRatioProperty);
    public static void SetMinContrastRatio(DependencyObject obj, double value) => obj.SetValue(MinContrastRatioProperty, value);

    private static void OnAutoForegroundChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
        {
            return;
        }

        bool enabled = GetAutoForeground(element);
        if (!enabled)
        {
            return;
        }

        if (!(bool)element.GetValue(IsHookedProperty))
        {
            element.SetValue(IsHookedProperty, true);
            element.Loaded += (_, _) => UpdateContrast(element);
            element.IsVisibleChanged += (_, args) =>
            {
                if (args.NewValue is true)
                {
                    UpdateContrast(element);
                }
            };

            HookPropertyChanges(element);
        }

        UpdateContrast(element);
    }

    private static void HookPropertyChanges(FrameworkElement element)
    {
        switch (element)
        {
            case System.Windows.Controls.Control ctrl:
                DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Control.BackgroundProperty, ctrl.GetType())
                    ?.AddValueChanged(ctrl, (_, _) => UpdateContrast(ctrl));
                DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Control.ForegroundProperty, ctrl.GetType())
                    ?.AddValueChanged(ctrl, (_, _) => UpdateContrast(ctrl));
                break;

            case Border border:
                DependencyPropertyDescriptor.FromProperty(Border.BackgroundProperty, typeof(Border))
                    ?.AddValueChanged(border, (_, _) => UpdateContrast(border));
                break;

            case System.Windows.Controls.Panel panel:
                DependencyPropertyDescriptor.FromProperty(System.Windows.Controls.Panel.BackgroundProperty, panel.GetType())
                    ?.AddValueChanged(panel, (_, _) => UpdateContrast(panel));
                break;

            case TextBlock tb:
                DependencyPropertyDescriptor.FromProperty(TextBlock.BackgroundProperty, typeof(TextBlock))
                    ?.AddValueChanged(tb, (_, _) => UpdateContrast(tb));
                DependencyPropertyDescriptor.FromProperty(TextBlock.ForegroundProperty, typeof(TextBlock))
                    ?.AddValueChanged(tb, (_, _) => UpdateContrast(tb));
                break;
        }
    }

    public static void UpdateContrast(FrameworkElement element)
    {
        if (!GetAutoForeground(element) || (bool)element.GetValue(IsUpdatingProperty))
        {
            return;
        }

        var bgColor = ResolveEffectiveBackgroundColor(element);
        if (bgColor is null)
        {
            return;
        }

        var fgBrush = GetForegroundBrush(element);
        if (fgBrush is not SolidColorBrush fgScb)
        {
            return;
        }

        double minRatio = Math.Max(3.0, GetMinContrastRatio(element));
        string bgHex = ContrastHelper.ToHex(bgColor.Value.R, bgColor.Value.G, bgColor.Value.B);
        string fgHex = ContrastHelper.ToHex(fgScb.Color.R, fgScb.Color.G, fgScb.Color.B);

        if (!ContrastHelper.AreColorsTooSimilar(bgHex, fgHex, minRatio))
        {
            return;
        }

        string safeHex = ContrastHelper.ResolveContrastingForegroundHex(
            bgHex,
            fgHex,
            lightFallbackHex: "#F8FAFC",
            darkFallbackHex: "#0B1120",
            minContrastRatio: minRatio);

        var safeColor = (MediaColor)MediaColorConverter.ConvertFromString(safeHex);
        var safeBrush = new SolidColorBrush(safeColor);
        safeBrush.Freeze();

        element.SetValue(IsUpdatingProperty, true);
        try
        {
            SetForegroundBrush(element, safeBrush);
        }
        finally
        {
            element.SetValue(IsUpdatingProperty, false);
        }
    }

    private static MediaColor? ResolveEffectiveBackgroundColor(DependencyObject start)
    {
        DependencyObject? current = start;
        while (current is not null)
        {
            MediaBrush? brush = current switch
            {
                System.Windows.Controls.Control c => c.Background,
                Border b => b.Background,
                System.Windows.Controls.Panel p => p.Background,
                TextBlock t => t.Background,
                _ => null
            };

            if (brush is SolidColorBrush scb && scb.Color.A >= 128)
            {
                return scb.Color;
            }

            current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
        }

        if (System.Windows.Application.Current?.Resources["BgCardBrush"] is SolidColorBrush cardBrush)
        {
            return cardBrush.Color;
        }

        return null;
    }

    private static MediaBrush? GetForegroundBrush(FrameworkElement element) => element switch
    {
        System.Windows.Controls.Control c => c.Foreground,
        TextBlock tb => tb.Foreground,
        _ => null
    };

    private static void SetForegroundBrush(FrameworkElement element, MediaBrush brush)
    {
        switch (element)
        {
            case System.Windows.Controls.Control c:
                c.SetCurrentValue(System.Windows.Controls.Control.ForegroundProperty, brush);
                break;
            case TextBlock tb:
                tb.SetCurrentValue(TextBlock.ForegroundProperty, brush);
                break;
        }
    }
}
