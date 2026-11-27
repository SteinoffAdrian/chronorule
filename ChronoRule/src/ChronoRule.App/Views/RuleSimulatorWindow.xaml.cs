using System.Windows;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class RuleSimulatorWindow : Window
{
    private readonly RuleSimulatorViewModel _viewModel;

    public RuleSimulatorWindow(RuleSimulatorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Icon = IconGenerator.CreateWindowIcon();
        viewModel.CloseRequested += (_, _) => Close();
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
    }
}
