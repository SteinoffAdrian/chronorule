using System.Windows;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.ViewModels;
using ChronoRule.Core.Localization;
using Forms = System.Windows.Forms;

namespace ChronoRule.App.Views;

public partial class RuleEditorWindow : Window
{
    private readonly RuleEditorViewModel _viewModel;

    public RuleEditorWindow(RuleEditorViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Icon = IconGenerator.CreateWindowIcon();

        viewModel.CloseRequested += (_, saved) =>
        {
            DialogResult = saved;
            Close();
        };
    }

    private void BrowseExecutable_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = LocalizationManager.Get("Ed_BrowseExeTitle"),
            Filter = LocalizationManager.Get("Ed_BrowseExeFilter")
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.NewActionExecutable = dialog.FileName;
        }
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = LocalizationManager.Get("Ed_BrowseFolderDesc")
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            _viewModel.NewActionFolderPath = dialog.SelectedPath;
        }
    }

    private void BrowseWatchedFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = LocalizationManager.Get("Ed_BrowseFolderDesc")
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            _viewModel.TriggerWatchedFolderPath = dialog.SelectedPath;
        }
    }

    private void BrowseSourceFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = LocalizationManager.Get("Ed_SourceFilePath")
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.NewActionSourceFilePath = dialog.FileName;
        }
    }

    private void BrowseDestinationFolder_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = LocalizationManager.Get("Ed_DestinationPath")
        };

        if (dialog.ShowDialog() == Forms.DialogResult.OK)
        {
            _viewModel.NewActionDestinationPath = dialog.SelectedPath;
        }
    }
}
