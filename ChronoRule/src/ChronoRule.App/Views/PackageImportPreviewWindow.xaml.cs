using System.Windows;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class PackageImportPreviewWindow : Window
{
    public PackageImportPreviewWindow(PackageImportPreviewViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
        Icon = IconGenerator.CreateWindowIcon();
        viewModel.CloseRequested += (_, ok) =>
        {
            DialogResult = ok;
            Close();
        };
    }
}
