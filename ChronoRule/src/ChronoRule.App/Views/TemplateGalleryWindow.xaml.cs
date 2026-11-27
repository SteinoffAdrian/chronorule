using System.Windows;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class TemplateGalleryWindow : Window
{
    public TemplateGalleryWindow(TemplateGalleryViewModel viewModel)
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
