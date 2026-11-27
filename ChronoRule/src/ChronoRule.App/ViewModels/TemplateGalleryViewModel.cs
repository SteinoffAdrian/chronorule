using System.Collections.ObjectModel;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed record TemplateCategoryFilterOption(RuleTemplateCategory? Category, string Label);

public sealed class TemplateGalleryViewModel : ObservableObject
{
    private readonly IReadOnlyList<RuleTemplateDefinition> _allTemplates;
    private TemplateCategoryFilterOption _selectedCategoryFilter;
    private string _searchText = string.Empty;
    private RuleTemplateDefinition? _selectedTemplate;

    public ObservableCollection<TemplateCategoryFilterOption> CategoryFilters { get; } = new();
    public ObservableCollection<RuleTemplateDefinition> FilteredTemplates { get; } = new();

    public TemplateCategoryFilterOption SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set
        {
            if (SetProperty(ref _selectedCategoryFilter, value))
            {
                ApplyFilter();
            }
        }
    }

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

    public RuleTemplateDefinition? SelectedTemplate
    {
        get => _selectedTemplate;
        set
        {
            if (SetProperty(ref _selectedTemplate, value))
            {
                OnPropertyChanged(nameof(HasSelectedTemplate));
                OnPropertyChanged(nameof(HasSelectedParameters));
                OnPropertyChanged(nameof(SelectedRiskLabel));
            }
        }
    }

    public bool HasSelectedTemplate => SelectedTemplate is not null;
    public bool HasSelectedParameters => SelectedTemplate is not null && SelectedTemplate.Parameters.Count > 0;
    public string SelectedRiskLabel => SelectedTemplate is null
        ? string.Empty
        : LocalizationManager.GetEnumLabel(SelectedTemplate.RiskLevel);

    public AutomationRule? CreatedRule { get; private set; }
    public event EventHandler<bool>? CloseRequested;

    public ICommand SelectCategoryCommand { get; }
    public ICommand UseTemplateCommand { get; }
    public ICommand CancelCommand { get; }

    public TemplateGalleryViewModel()
    {
        _allTemplates = RuleTemplateFactory.GetGalleryDefinitions();

        CategoryFilters.Add(new TemplateCategoryFilterOption(null, LocalizationManager.Get("TplGal_AllCategories")));
        foreach (var cat in Enum.GetValues<RuleTemplateCategory>())
        {
            CategoryFilters.Add(new TemplateCategoryFilterOption(cat, LocalizationManager.GetEnumLabel(cat)));
        }

        _selectedCategoryFilter = CategoryFilters[0];

        SelectCategoryCommand = new RelayCommand(p =>
        {
            if (p is TemplateCategoryFilterOption opt) SelectedCategoryFilter = opt;
        });
        UseTemplateCommand = new RelayCommand(UseSelectedTemplate);
        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(this, false));

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        FilteredTemplates.Clear();
        var q = SearchText.Trim();
        foreach (var tpl in _allTemplates)
        {
            if (SelectedCategoryFilter.Category.HasValue && tpl.Category != SelectedCategoryFilter.Category.Value)
            {
                continue;
            }
            if (!string.IsNullOrWhiteSpace(q))
            {
                bool match = tpl.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || tpl.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || tpl.CategoryLabel.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (!match) continue;
            }
            FilteredTemplates.Add(tpl);
        }

        SelectedTemplate = FilteredTemplates.FirstOrDefault();
    }

    private void UseSelectedTemplate()
    {
        if (SelectedTemplate is null) return;
        if (!Enum.TryParse<RuleTemplateKind>(SelectedTemplate.KindKey, out var kind)) return;

        var parameters = SelectedTemplate.Parameters
            .ToDictionary(p => p.Key, p => p.CurrentValue ?? p.DefaultValue, StringComparer.OrdinalIgnoreCase);

        CreatedRule = RuleTemplateFactory.Create(kind, parameters);
        CloseRequested?.Invoke(this, true);
    }
}
