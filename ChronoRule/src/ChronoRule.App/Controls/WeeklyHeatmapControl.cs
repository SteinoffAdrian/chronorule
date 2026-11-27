using System.Windows;
using System.Windows.Controls;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.App.Controls;

public sealed class WeeklyHeatmapControl : System.Windows.Controls.UserControl
{
    public static readonly DependencyProperty HeatmapDataProperty =
        DependencyProperty.Register(
            nameof(HeatmapData),
            typeof(WeeklyHeatmapData),
            typeof(WeeklyHeatmapControl),
            new PropertyMetadata(null, OnHeatmapChanged));

    public WeeklyHeatmapData? HeatmapData
    {
        get => (WeeklyHeatmapData?)GetValue(HeatmapDataProperty);
        set => SetValue(HeatmapDataProperty, value);
    }

    private readonly Grid _grid = new();
    private readonly Border[,] _cells = new Border[7, 24];
    private readonly Border[,] _fills = new Border[7, 24];
    private readonly TextBlock[] _dayHeaders = new TextBlock[7];

    public WeeklyHeatmapControl()
    {
        BuildVisualTree();
        Content = _grid;
        Loaded += (_, _) => RenderHeatmap();
    }

    private void BuildVisualTree()
    {
        _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        for (int h = 0; h < 24; h++)
        {
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int h = 0; h < 24; h++)
        {
            var hourText = new TextBlock
            {
                Text = h % 3 == 0 ? $"{h:D2}" : string.Empty,
                FontSize = 10,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4)
            };
            hourText.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetRow(hourText, 0);
            Grid.SetColumn(hourText, h + 1);
            _grid.Children.Add(hourText);
        }

        for (int d = 0; d < 7; d++)
        {
            _grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });

            var dayLbl = new TextBlock
            {
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 2)
            };
            dayLbl.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            Grid.SetRow(dayLbl, d + 1);
            Grid.SetColumn(dayLbl, 0);
            _grid.Children.Add(dayLbl);
            _dayHeaders[d] = dayLbl;

            for (int h = 0; h < 24; h++)
            {
                var fill = new Border
                {
                    CornerRadius = new CornerRadius(2.5),
                    Opacity = 0.0
                };
                fill.SetResourceReference(Border.BackgroundProperty, "PrimaryBrush");

                var cell = new Border
                {
                    CornerRadius = new CornerRadius(3),
                    Margin = new Thickness(1.5),
                    BorderThickness = new Thickness(1),
                    Child = fill
                };
                cell.SetResourceReference(Border.BackgroundProperty, "BgSubtleSurfaceBrush");
                cell.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

                Grid.SetRow(cell, d + 1);
                Grid.SetColumn(cell, h + 1);
                _grid.Children.Add(cell);
                _cells[d, h] = cell;
                _fills[d, h] = fill;
            }
        }
    }

    private static void OnHeatmapChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WeeklyHeatmapControl ctrl)
        {
            ctrl.RenderHeatmap();
        }
    }

    public void RenderHeatmap()
    {
        var data = HeatmapData;
        if (data is null || data.Cells.Count == 0)
        {
            for (int d = 0; d < 7; d++)
            {
                _dayHeaders[d].Text = string.Empty;
                for (int h = 0; h < 24; h++)
                {
                    _fills[d, h].Opacity = 0.0;
                    _cells[d, h].ToolTip = null;
                }
            }
            return;
        }

        foreach (var cellData in data.Cells)
        {
            if (cellData.DayIndex < 0 || cellData.DayIndex >= 7 || cellData.Hour < 0 || cellData.Hour >= 24)
            {
                continue;
            }

            _dayHeaders[cellData.DayIndex].Text = cellData.DayLabel;
            var cell = _cells[cellData.DayIndex, cellData.Hour];
            var fill = _fills[cellData.DayIndex, cellData.Hour];

            if (cellData.TotalActiveMinutes <= 0.1)
            {
                fill.Opacity = 0.0;
                cell.ToolTip = $"{cellData.DayLabel} {cellData.Hour:D2}:00 · 0m";
            }
            else
            {
                fill.Opacity = Math.Clamp(0.20 + cellData.Intensity * 0.80, 0.20, 1.0);
                string appPart = string.IsNullOrWhiteSpace(cellData.TopApplication) ? string.Empty : $" · {cellData.TopApplication}";
                cell.ToolTip = LocalizationManager.Format(
                    "Stat_HeatmapTooltipFormat",
                    cellData.DayLabel,
                    cellData.Hour,
                    Math.Round(cellData.TotalActiveMinutes),
                    Math.Round(cellData.FocusedMinutes)) + appPart;
            }
        }
    }
}
