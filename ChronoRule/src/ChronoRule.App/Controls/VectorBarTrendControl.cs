using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using WpfPoint = System.Windows.Point;
using WpfRectangle = System.Windows.Shapes.Rectangle;

namespace ChronoRule.App.Controls;

public sealed class VectorBarTrendControl : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty PointsProperty =
        DependencyProperty.Register(
            nameof(Points),
            typeof(IReadOnlyList<DailyFocusScorePoint>),
            typeof(VectorBarTrendControl),
            new PropertyMetadata(null, OnPointsChanged));

    public IReadOnlyList<DailyFocusScorePoint>? Points
    {
        get => (IReadOnlyList<DailyFocusScorePoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    private readonly Canvas _canvas = new() { ClipToBounds = true };

    public VectorBarTrendControl()
    {
        Content = _canvas;
        MinHeight = 132;
        SizeChanged += (_, _) => Redraw();
        Loaded += (_, _) => Redraw();
    }

    private static void OnPointsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is VectorBarTrendControl ctrl)
        {
            ctrl.Redraw();
        }
    }

    public void Redraw()
    {
        _canvas.Children.Clear();

        double w = _canvas.ActualWidth > 20 ? _canvas.ActualWidth : 420;
        double h = _canvas.ActualHeight > 20 ? _canvas.ActualHeight : 140;

        var points = Points;
        if (points is null || points.Count == 0)
        {
            return;
        }

        double topPad = 14;
        double bottomPad = 24;
        double chartH = Math.Max(30, h - topPad - bottomPad);
        double leftPad = 6;
        double usableW = Math.Max(40, w - leftPad * 2);

        // 70-point Focus Target Reference Dashed Line
        double targetY = topPad + chartH * (1.0 - 0.70);
        var refLine = new Line
        {
            X1 = leftPad,
            X2 = leftPad + usableW,
            Y1 = targetY,
            Y2 = targetY,
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Opacity = 0.55
        };
        refLine.SetResourceReference(Shape.StrokeProperty, "BorderStrongBrush");
        _canvas.Children.Add(refLine);

        // Baseline
        var baseLine = new Line
        {
            X1 = leftPad,
            X2 = leftPad + usableW,
            Y1 = topPad + chartH,
            Y2 = topPad + chartH,
            StrokeThickness = 1
        };
        baseLine.SetResourceReference(Shape.StrokeProperty, "BorderSubtleBrush");
        _canvas.Children.Add(baseLine);

        int count = points.Count;
        double slotW = usableW / count;
        double barW = Math.Clamp(slotW * 0.48, 8, 34);
        long maxActiveSecs = Math.Max(3600, points.Max(p => p.ActiveSeconds));

        var trendGeoPoints = new PointCollection();

        for (int i = 0; i < count; i++)
        {
            var pt = points[i];
            double centerX = leftPad + slotW * i + slotW / 2.0;

            // Active time bar (soft surface fill behind focus score curve)
            double activeH = Math.Max(3, (pt.ActiveSeconds / (double)maxActiveSecs) * chartH);
            var bar = new WpfRectangle
            {
                Width = barW,
                Height = activeH,
                RadiusX = 3,
                RadiusY = 3,
                Opacity = pt.GoalMet ? 0.36 : 0.22,
                ToolTip = $"{pt.DateLocal:dd/MM} · {LocalizationManager.Get("Stat_FocusScoreLabel")}: {pt.Score}/100 · {pt.ActiveMinutes}m ({pt.DeepFocusMinutes}m deep)"
            };
            bar.SetResourceReference(Shape.FillProperty, pt.GoalMet ? "SuccessBrush" : "PrimaryBrush");
            Canvas.SetLeft(bar, centerX - barW / 2.0);
            Canvas.SetTop(bar, topPad + chartH - activeH);
            _canvas.Children.Add(bar);

            // Day X-axis label
            var lbl = new TextBlock
            {
                Text = count <= 10 ? pt.DayLabel : pt.DateText,
                FontSize = 10,
                Width = Math.Max(26, slotW),
                TextAlignment = TextAlignment.Center
            };
            lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Canvas.SetLeft(lbl, centerX - lbl.Width / 2.0);
            Canvas.SetTop(lbl, topPad + chartH + 5);
            _canvas.Children.Add(lbl);

            // Focus score node point
            double scoreY = topPad + chartH * (1.0 - Math.Clamp(pt.Score, 0, 100) / 100.0);
            trendGeoPoints.Add(new WpfPoint(centerX, scoreY));
        }

        // Vector polyline connecting daily focus scores (0-100)
        if (trendGeoPoints.Count >= 2)
        {
            var poly = new Polyline
            {
                Points = trendGeoPoints,
                StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round
            };
            poly.SetResourceReference(Shape.StrokeProperty, "PrimaryBrush");
            _canvas.Children.Add(poly);
        }

        for (int i = 0; i < trendGeoPoints.Count; i++)
        {
            var p = trendGeoPoints[i];
            var pt = points[i];
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                StrokeThickness = 1.5,
                ToolTip = $"{pt.DateLocal:dd/MM} · {LocalizationManager.Get("Stat_FocusScoreLabel")}: {pt.Score}/100 · {pt.DeepBlocksCount} deep"
            };
            dot.SetResourceReference(Shape.FillProperty, pt.Score >= 70 ? "SuccessBrush" : "PrimaryBrush");
            dot.SetResourceReference(Shape.StrokeProperty, "BgCardBrush");
            Canvas.SetLeft(dot, p.X - 4);
            Canvas.SetTop(dot, p.Y - 4);
            _canvas.Children.Add(dot);
        }
    }
}
