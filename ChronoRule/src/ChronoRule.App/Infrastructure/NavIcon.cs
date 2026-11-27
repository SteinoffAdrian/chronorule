using System.Windows;
using MediaGeometry = System.Windows.Media.Geometry;

namespace ChronoRule.App.Infrastructure;

/// <summary>
/// Attached dependency properties enabling unified vector icons and collapsible navigation mode across WPF button templates.
/// </summary>
public static class NavIcon
{
    public static readonly DependencyProperty GeometryProperty = DependencyProperty.RegisterAttached(
        "Geometry",
        typeof(MediaGeometry),
        typeof(NavIcon),
        new PropertyMetadata(null));

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.RegisterAttached(
        "IsCompact",
        typeof(bool),
        typeof(NavIcon),
        new PropertyMetadata(false));

    public static MediaGeometry? GetGeometry(DependencyObject obj) => (MediaGeometry?)obj.GetValue(GeometryProperty);
    public static void SetGeometry(DependencyObject obj, MediaGeometry? value) => obj.SetValue(GeometryProperty, value);

    public static bool GetIsCompact(DependencyObject obj) => (bool)obj.GetValue(IsCompactProperty);
    public static void SetIsCompact(DependencyObject obj, bool value) => obj.SetValue(IsCompactProperty, value);
}
