using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class ActivityView : System.Windows.Controls.UserControl
{
    public ActivityView()
    {
        InitializeComponent();
    }

    private void SessionsGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row is not null)
        {
            row.IsSelected = true;
            row.Focus();
        }
    }

    private void SessionsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row is not null && DataContext is ActivityViewModel vm && vm.InspectSessionCommand.CanExecute(row.Item))
        {
            vm.InspectSessionCommand.Execute(row.Item);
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
