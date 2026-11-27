using System.Windows;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class WelcomeWizardWindow : Window
{
    public WelcomeWizardWindow(WelcomeWizardViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        viewModel.CloseRequested += (_, result) =>
        {
            try
            {
                DialogResult = result;
            }
            catch (InvalidOperationException)
            {
                Close();
            }
        };
        Loaded += async (_, _) => await viewModel.InitializeAsync();
    }
}
