using System.Collections.ObjectModel;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.Views;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed class CategoryFilterOption
{
    public long? Id { get; init; }
    public string Name { get; set; } = string.Empty;
}

public sealed class DetectedAppItemViewModel : ObservableObject
{
    private readonly IActivityRepository _activityRepository;
    private readonly IAppLogger _logger;
    private Category _selectedCategory;
    private bool _isExcluded;

    public DetectedApplication Model { get; }
    public IReadOnlyList<Category> AvailableCategories { get; }

    public string ProcessName => Model.ProcessName;
    public string DisplayName => Model.DisplayName;
    public string ExecutablePath => Model.ExecutablePath;
    public DateTime LastSeenLocal => Model.LastSeenUtc.ToLocalTime();

    public Category SelectedCategory
    {
        get => _selectedCategory;
        set
        {
            if (SetProperty(ref _selectedCategory, value) && value is not null)
            {
                Model.CategoryId = value.Id;
                Model.CategoryName = value.Name;
                Model.CategoryColorHex = value.ColorHex;
                _ = PersistCategoryChangeAsync(value.Id);
            }
        }
    }

    public bool IsExcluded
    {
        get => _isExcluded;
        set
        {
            if (SetProperty(ref _isExcluded, value))
            {
                Model.IsExcluded = value;
                _ = PersistExclusionChangeAsync(value);
            }
        }
    }

    public DetectedAppItemViewModel(
        DetectedApplication model,
        IReadOnlyList<Category> availableCategories,
        IActivityRepository activityRepository,
        IAppLogger logger)
    {
        Model = model;
        AvailableCategories = availableCategories;
        _activityRepository = activityRepository;
        _logger = logger;

        _selectedCategory = availableCategories.FirstOrDefault(c => c.Id == model.CategoryId)
            ?? availableCategories.First();
        _isExcluded = model.IsExcluded;
    }

    private async Task PersistCategoryChangeAsync(long categoryId)
    {
        try
        {
            await _activityRepository.UpdateApplicationCategoryAsync(Model.Id, categoryId);
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(DetectedAppItemViewModel), $"Error actualizando categoría de {ProcessName}.", ex);
        }
    }

    private async Task PersistExclusionChangeAsync(bool excluded)
    {
        try
        {
            await _activityRepository.SetApplicationExcludedAsync(Model.Id, excluded);
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(DetectedAppItemViewModel), $"Error actualizando exclusión de {ProcessName}.", ex);
        }
    }
}

public sealed class ActivityViewModel : ObservableObject
{
    private readonly IActivityRepository _activityRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly IClipboardService _clipboardService;
    private readonly IAppLogger _logger;
    private Func<AutomationRule, Task>? _createRuleFromDraftAsync;

    private DateTime _startDate = DateTime.Today;
    private DateTime _endDate = DateTime.Today;
    private string _searchQuery = string.Empty;
    private bool _includeIdle = true;
    private CategoryFilterOption? _selectedCategoryFilter;
    private ActivitySession? _selectedSession;
    private string _feedbackMessage = string.Empty;
    private int _loadingDepth;

    public ObservableCollection<ActivitySession> Sessions { get; } = new();
    public ObservableCollection<DetectedAppItemViewModel> DetectedApplications { get; } = new();
    public ObservableCollection<CategoryFilterOption> CategoryFilters { get; } = new();

    public DateTime StartDate
    {
        get => _startDate;
        set => SetProperty(ref _startDate, value);
    }

    public DateTime EndDate
    {
        get => _endDate;
        set => SetProperty(ref _endDate, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set => SetProperty(ref _searchQuery, value);
    }

    public bool IncludeIdle
    {
        get => _includeIdle;
        set => SetProperty(ref _includeIdle, value);
    }

    public CategoryFilterOption? SelectedCategoryFilter
    {
        get => _selectedCategoryFilter;
        set => SetProperty(ref _selectedCategoryFilter, value);
    }

    public ActivitySession? SelectedSession
    {
        get => _selectedSession;
        set => SetProperty(ref _selectedSession, value);
    }

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        private set => SetProperty(ref _feedbackMessage, value);
    }

    public bool IsLoading => _loadingDepth > 0;
    public bool IsSessionsEmpty => !IsLoading && Sessions.Count == 0;

    public ICommand ApplyFiltersCommand { get; }
    public ICommand ClearFiltersCommand { get; }
    public ICommand InspectSessionCommand { get; }
    public ICommand CopySessionTabIdCommand { get; }
    public ICommand CreateRuleFromSessionCommand { get; }
    public ICommand DeleteDisplayedRangeCommand { get; }
    public ICommand DeleteAppHistoryCommand { get; }

    public ActivityViewModel(
        IActivityRepository activityRepository,
        ICategoryRepository categoryRepository,
        IAppLogger logger,
        IClipboardService? clipboardService = null,
        Func<AutomationRule, Task>? createRuleFromDraftAsync = null)
    {
        _activityRepository = activityRepository;
        _categoryRepository = categoryRepository;
        _logger = logger;
        _clipboardService = clipboardService ?? new WpfClipboardService();
        _createRuleFromDraftAsync = createRuleFromDraftAsync;

        ApplyFiltersCommand = new AsyncRelayCommand(LoadSessionsAsync);
        ClearFiltersCommand = new AsyncRelayCommand(async () =>
        {
            StartDate = DateTime.Today;
            EndDate = DateTime.Today;
            SearchQuery = string.Empty;
            IncludeIdle = true;
            SelectedCategoryFilter = CategoryFilters.FirstOrDefault();
            await LoadSessionsAsync();
        });

        InspectSessionCommand = new AsyncRelayCommand(p => InspectSessionAsync(p as ActivitySession ?? SelectedSession));
        CopySessionTabIdCommand = new RelayCommand(p => CopySessionTabId(p as ActivitySession ?? SelectedSession));
        CreateRuleFromSessionCommand = new AsyncRelayCommand(p => CreateRuleFromSessionAsync(p?.ToString() ?? "trigger"));
        DeleteDisplayedRangeCommand = new AsyncRelayCommand(DeleteDisplayedRangeAsync);
        DeleteAppHistoryCommand = new AsyncRelayCommand(p => DeleteAppHistoryAsync(p as ActivitySession ?? SelectedSession));

        LocalizationManager.LanguageChanged += (_, _) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () => await LoadAsync());
        };
    }

    public void SetCreateRuleHandler(Func<AutomationRule, Task> handler)
    {
        _createRuleFromDraftAsync = handler;
    }

    private void SetLoadingDelta(int delta)
    {
        _loadingDepth = Math.Max(0, _loadingDepth + delta);
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsSessionsEmpty));
    }

    public async Task LoadAsync()
    {
        SetLoadingDelta(1);
        try
        {
            var categories = await _categoryRepository.GetAllAsync();

            long? previousSelection = SelectedCategoryFilter?.Id;
            CategoryFilters.Clear();
            CategoryFilters.Add(new CategoryFilterOption { Id = null, Name = LocalizationManager.Get("Act_AllCategories") });
            foreach (var c in categories)
            {
                CategoryFilters.Add(new CategoryFilterOption { Id = c.Id, Name = c.Name });
            }
            SelectedCategoryFilter = CategoryFilters.FirstOrDefault(x => x.Id == previousSelection)
                ?? CategoryFilters.FirstOrDefault();

            var apps = await _activityRepository.GetApplicationsAsync();
            DetectedApplications.Clear();
            foreach (var app in apps.Where(a => !string.Equals(a.ProcessName, "__idle__", StringComparison.OrdinalIgnoreCase)))
            {
                DetectedApplications.Add(new DetectedAppItemViewModel(app, categories, _activityRepository, _logger));
            }

            await LoadSessionsAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(ActivityViewModel), "Error cargando actividad.", ex);
        }
        finally
        {
            SetLoadingDelta(-1);
        }
    }

    public async Task LoadSessionsAsync()
    {
        SetLoadingDelta(1);
        try
        {
            var end = EndDate < StartDate ? StartDate : EndDate;
            var sessions = await _activityRepository.QuerySessionsAsync(
                StartDate,
                end,
                SelectedCategoryFilter?.Id,
                SearchQuery,
                IncludeIdle,
                limit: 1500);

            Sessions.Clear();
            foreach (var s in sessions)
            {
                Sessions.Add(s);
            }
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(ActivityViewModel), "Error consultando sesiones.", ex);
        }
        finally
        {
            SetLoadingDelta(-1);
        }
    }

    private async Task InspectSessionAsync(ActivitySession? session)
    {
        if (session is null) return;

        var detailVm = HistoryDetailViewModel.FromSession(session, _clipboardService);
        var window = new HistoryDetailWindow(detailVm)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        window.ShowDialog();

        if (detailVm.PendingRuleDraft is not null && _createRuleFromDraftAsync is not null)
        {
            await _createRuleFromDraftAsync(detailVm.PendingRuleDraft);
        }
    }

    private void CopySessionTabId(ActivitySession? session)
    {
        if (session is null) return;
        var tabId = session.ResolvedTabIdentifier;
        _clipboardService.SetText(tabId);
        FeedbackMessage = LocalizationManager.Format("Act_TabIdCopiedFormat", tabId);
    }

    private async Task CreateRuleFromSessionAsync(string mode)
    {
        var session = SelectedSession;
        if (session is null || _createRuleFromDraftAsync is null) return;

        var draft = HistoryDetailViewModel.BuildRuleDraft(
            mode,
            session.ProcessName,
            session.ApplicationName,
            session.WindowTitle ?? string.Empty,
            session.ResolvedTabIdentifier);

        await _createRuleFromDraftAsync(draft);
    }

    private async Task DeleteDisplayedRangeAsync()
    {
        var end = EndDate < StartDate ? StartDate : EndDate;
        var confirm = System.Windows.MessageBox.Show(
            LocalizationManager.Format("Act_ConfirmDeleteRangeFormat", StartDate.ToString("dd/MM/yyyy"), end.ToString("dd/MM/yyyy")),
            LocalizationManager.Get("Act_DeleteRangeBtn"),
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        int deleted = await _activityRepository.DeleteSessionsByRangeAsync(StartDate, end);
        await LoadSessionsAsync();
        FeedbackMessage = LocalizationManager.Format("Act_DeletedSessionsFormat", deleted);
    }

    private async Task DeleteAppHistoryAsync(ActivitySession? session)
    {
        if (session is null || string.IsNullOrWhiteSpace(session.ProcessName)) return;

        var confirm = System.Windows.MessageBox.Show(
            LocalizationManager.Format("Act_ConfirmDeleteAppFormat", session.ApplicationName, session.ProcessName),
            LocalizationManager.Get("Act_CtxDeleteAppHistory"),
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        int deleted = await _activityRepository.DeleteSessionsByApplicationAsync(session.ApplicationId);
        await LoadAsync();
        FeedbackMessage = LocalizationManager.Format("Act_DeletedSessionsFormat", deleted);
    }
}
