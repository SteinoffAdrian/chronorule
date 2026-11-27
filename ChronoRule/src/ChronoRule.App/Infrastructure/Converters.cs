using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using MediaColor = System.Windows.Media.Color;
using MediaColorConverter = System.Windows.Media.ColorConverter;

namespace ChronoRule.App.Infrastructure;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is bool flag && flag;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool visible = value is Visibility v && v == Visibility.Visible;
        return Invert ? !visible : visible;
    }
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : value;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : value;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool isNotNull = value is not null && (value is not string s || !string.IsNullOrWhiteSpace(s));
        if (Invert) isNotNull = !isNotNull;
        return isNotNull ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class DurationSecondsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        long totalSeconds = value switch
        {
            long l => l,
            int i => i,
            double d => (long)d,
            _ => 0
        };

        if (totalSeconds < 0) totalSeconds = 0;
        var ts = TimeSpan.FromSeconds(totalSeconds);
        if (ts.TotalHours >= 1)
        {
            return $"{(int)ts.TotalHours}h {ts.Minutes:D2}m {ts.Seconds:D2}s";
        }
        if (ts.Minutes > 0)
        {
            return $"{ts.Minutes}m {ts.Seconds:D2}s";
        }
        return $"{ts.Seconds}s";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is string hex && !string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                var color = (MediaColor)MediaColorConverter.ConvertFromString(hex);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
            catch
            {
            }
        }
        return new SolidColorBrush(MediaColor.FromRgb(100, 116, 139));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ExecutionStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is ExecutionStatus status
            ? status switch
            {
                ExecutionStatus.Success => new SolidColorBrush(MediaColor.FromRgb(22, 163, 74)),
                ExecutionStatus.Warning => new SolidColorBrush(MediaColor.FromRgb(217, 119, 6)),
                ExecutionStatus.Failed => new SolidColorBrush(MediaColor.FromRgb(220, 38, 38)),
                ExecutionStatus.Blocked => new SolidColorBrush(MediaColor.FromRgb(185, 28, 28)),
                ExecutionStatus.Skipped => new SolidColorBrush(MediaColor.FromRgb(100, 116, 139)),
                _ => new SolidColorBrush(MediaColor.FromRgb(100, 116, 139))
            }
            : new SolidColorBrush(MediaColor.FromRgb(100, 116, 139));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class ZeroToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        int count = value switch
        {
            int i => i,
            long l => (int)l,
            _ => 0
        };
        return count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class EnumDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value switch
        {
            ExecutionStatus s => LocalizationManager.GetEnumLabel(s),
            SessionState st => LocalizationManager.GetEnumLabel(st),
            TriggerType t => LocalizationManager.GetEnumLabel(t),
            ScheduleRecurrence r => LocalizationManager.GetEnumLabel(r),
            ConditionType c => LocalizationManager.GetEnumLabel(c),
            ActionType a => LocalizationManager.GetEnumLabel(a),
            AppLanguage l => LocalizationManager.GetEnumLabel(l),
            ThemeMode tm => LocalizationManager.GetEnumLabel(tm),
            StyleProfile sp => LocalizationManager.GetEnumLabel(sp),
            AccentPreset ap => LocalizationManager.GetEnumLabel(ap),
            UiDensity ud => LocalizationManager.GetEnumLabel(ud),
            CornerStyle cs => LocalizationManager.GetEnumLabel(cs),
            BorderContrastMode bcm => LocalizationManager.GetEnumLabel(bcm),
            FontScaleMode fsm => LocalizationManager.GetEnumLabel(fsm),
            TitleMatchMode tmm => LocalizationManager.GetEnumLabel(tmm),
            ConditionMatchMode cmm => LocalizationManager.GetEnumLabel(cmm),
            VariableScope vs => LocalizationManager.GetEnumLabel(vs),
            VariableDataType vdt => LocalizationManager.GetEnumLabel(vdt),
            VariableOperation vop => LocalizationManager.GetEnumLabel(vop),
            VariableCompareOperator vco => LocalizationManager.GetEnumLabel(vco),
            FlowStepType fst => LocalizationManager.GetEnumLabel(fst),
            UndoCommandType uct => LocalizationManager.GetEnumLabel(uct),
            ConfirmationRiskLevel crl => LocalizationManager.GetEnumLabel(crl),
            RuleDiagnosticSeverity rds => LocalizationManager.GetEnumLabel(rds),
            RuleDiagnosticKind rdk => LocalizationManager.GetEnumLabel(rdk),
            RuleTemplateCategory rtc => LocalizationManager.GetEnumLabel(rtc),
            PluginPermission pp => LocalizationManager.GetEnumLabel(pp),
            PluginApprovalStatus pas => LocalizationManager.GetEnumLabel(pas),
            AiAssistantProvider aap => LocalizationManager.GetEnumLabel(aap),
            _ => value?.ToString() ?? string.Empty
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
