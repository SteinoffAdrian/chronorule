using System.Collections.ObjectModel;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Models;

namespace ChronoRule.App.ViewModels;

public sealed class CommandPaletteViewModel : ObservableObject
{
    private readonly IReadOnlyList<CommandPaletteItem> _allItems;
    private string _searchText = string.Empty;
    private CommandPaletteItem? _selectedItem;

    public ObservableCollection<CommandPaletteItem> FilteredItems { get; } = new();

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public CommandPaletteItem? SelectedItem
    {
        get => _selectedItem;
        set => SetProperty(ref _selectedItem, value);
    }

    public ICommand ExecuteSelectedCommand { get; }

    public event EventHandler<CommandPaletteItem>? Executed;

    public CommandPaletteViewModel(IReadOnlyList<CommandPaletteItem> items)
    {
        _allItems = items;
        ExecuteSelectedCommand = new AsyncRelayCommand(ExecuteSelectedAsync);
        ApplyFilter();
    }

    public static IReadOnlyList<CommandPaletteItem> Filter(IReadOnlyList<CommandPaletteItem> source, string? query)
        => CommandPaletteFilter.Filter(source, query);

    private void ApplyFilter()
    {
        var matches = Filter(_allItems, _searchText);
        FilteredItems.Clear();
        foreach (var item in matches)
        {
            FilteredItems.Add(item);
        }
        SelectedItem = FilteredItems.FirstOrDefault();
    }

    public void MoveSelection(int delta)
    {
        if (FilteredItems.Count == 0) return;
        int idx = SelectedItem is null ? 0 : FilteredItems.IndexOf(SelectedItem);
        if (idx < 0) idx = 0;
        int next = (idx + delta + FilteredItems.Count) % FilteredItems.Count;
        SelectedItem = FilteredItems[next];
    }

    public async Task ExecuteSelectedAsync()
    {
        var target = SelectedItem ?? FilteredItems.FirstOrDefault();
        if (target is null) return;

        await target.ExecuteAsync();
        Executed?.Invoke(this, target);
    }
}
