using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class ExecutionHistoryView : System.Windows.Controls.UserControl
{
    public ExecutionHistoryView()
    {
        InitializeComponent();
    }

    private void LogsGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row is not null)
        {
            row.IsSelected = true;
            row.Focus();
        }
    }

    private void LogsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row is not null && DataContext is ExecutionHistoryViewModel vm && vm.InspectLogCommand.CanExecute(row.Item))
        {
            vm.InspectLogCommand.Execute(row.Item);
        }
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T target)
            {
                return target;
            }
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}
