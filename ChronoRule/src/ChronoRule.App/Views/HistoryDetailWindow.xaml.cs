using System.Windows;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class HistoryDetailWindow : Window
{
    public HistoryDetailWindow(HistoryDetailViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Icon = IconGenerator.CreateWindowIcon();
        viewModel.CloseRequested += (_, _) => Close();
    }
}
