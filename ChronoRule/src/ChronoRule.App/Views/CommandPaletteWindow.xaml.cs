using System.Windows;
using System.Windows.Input;
using ChronoRule.App.ViewModels;

namespace ChronoRule.App.Views;

public partial class CommandPaletteWindow : Window
{
    private readonly CommandPaletteViewModel _viewModel;
    private bool _isClosing;

    public CommandPaletteWindow(CommandPaletteViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        _viewModel.Executed += (_, _) => CloseSafely();
        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            Keyboard.Focus(SearchBox);
        };
    }

    private void OnWindowPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                CloseSafely();
                break;
            case Key.Down:
                e.Handled = true;
                _viewModel.MoveSelection(1);
                ScrollSelectedIntoView();
                break;
            case Key.Up:
                e.Handled = true;
                _viewModel.MoveSelection(-1);
                ScrollSelectedIntoView();
                break;
            case Key.Enter:
                e.Handled = true;
                _ = _viewModel.ExecuteSelectedAsync();
                break;
        }
    }

    private void ScrollSelectedIntoView()
    {
        if (_viewModel.SelectedItem is not null)
        {
            ResultsList.ScrollIntoView(_viewModel.SelectedItem);
        }
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
    {
        _ = _viewModel.ExecuteSelectedAsync();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        CloseSafely();
    }

    private void CloseSafely()
    {
        if (_isClosing) return;
        _isClosing = true;
        try
        {
            Close();
        }
        catch
        {
        }
    }
}
