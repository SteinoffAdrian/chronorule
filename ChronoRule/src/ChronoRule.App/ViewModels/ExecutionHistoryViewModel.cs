using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.Views;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed class RuleFilterOption
{
    public Guid? Id { get; init; }
    public string Name { get; init; } = string.Empty;
}

public sealed class StatusFilterOption
{
    public ExecutionStatus? Status { get; init; }
    public string Name { get; init; } = string.Empty;
}

public sealed class ExecutionHistoryViewModel : ObservableObject
{
    private readonly IExecutionLogRepository _logRepository;
    private readonly IRuleRepository _ruleRepository;
    private readonly IClipboardService _clipboardService;
    private readonly IAppLogger _logger;
    private readonly IUndoService? _undoService;
    private Func<AutomationRule, Task>? _createRuleFromDraftAsync;

    private RuleFilterOption? _selectedRuleFilter;
    private StatusFilterOption? _selectedStatusFilter;
    private RuleExecutionLog? _selectedLog;
    private string _feedbackMessage = string.Empty;
    private int _loadingDepth;

    public ObservableCollection<RuleExecutionLog> Logs { get; } = new();
    public ObservableCollection<RuleFilterOption> RuleFilters { get; } = new();
    public ObservableCollection<StatusFilterOption> StatusFilters { get; } = new();

    public RuleFilterOption? SelectedRuleFilter
    {
        get => _selectedRuleFilter;
        set
        {
            if (SetProperty(ref _selectedRuleFilter, value))
            {
                _ = QueryLogsAsync();
            }
        }
    }

    public StatusFilterOption? SelectedStatusFilter
    {
        get => _selectedStatusFilter;
        set
        {
            if (SetProperty(ref _selectedStatusFilter, value))
            {
                _ = QueryLogsAsync();
            }
        }
    }

    public RuleExecutionLog? SelectedLog
    {
        get => _selectedLog;
        set
        {
            if (SetProperty(ref _selectedLog, value))
            {
                OnPropertyChanged(nameof(SelectedErrorDisplay));
                OnPropertyChanged(nameof(SelectedTraceSummaryDisplay));
                OnPropertyChanged(nameof(CanUndoSelectedLog));
            }
        }
    }

    public string SelectedErrorDisplay =>
        SelectedLog is not null && !string.IsNullOrWhiteSpace(SelectedLog.ErrorMessage)
            ? LocalizationManager.Format("Hist_ErrorPrefix", SelectedLog.ErrorMessage)
            : string.Empty;

    public string SelectedTraceSummaryDisplay
    {
        get
        {
            if (SelectedLog is null) return string.Empty;
            var conds = SelectedLog.ConditionTrace;
            var steps = SelectedLog.ExecutionTrace;
            if (conds.Count == 0 && steps.Count == 0) return string.Empty;
            var condPart = conds.Count > 0
                ? string.Join(" | ", conds.Select(c => $"{c.StatusSymbol} {c.Summary}"))
                : string.Empty;
            var stepPart = steps.Count > 0
                ? string.Join(" -> ", steps.Select(s => $"[{s.BranchPath}] {s.Label}"))
                : string.Empty;
            return string.Join(Environment.NewLine, new[] { condPart, stepPart }.Where(x => !string.IsNullOrWhiteSpace(x)));
        }
    }

    public bool CanUndoSelectedLog =>
        SelectedLog is not null &&
        _undoService is not null &&
        _undoService.GetAvailableUndoActions().Any(u => u.ExecutionLogId == SelectedLog.Id);

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        private set => SetProperty(ref _feedbackMessage, value);
    }

    public bool IsLoading => _loadingDepth > 0;
    public bool IsHistoryEmpty => !IsLoading && Logs.Count == 0;

    public ICommand RefreshCommand { get; }
    public ICommand ResetFiltersCommand { get; }
    public ICommand ClearAllCommand { get; }
    public ICommand InspectLogCommand { get; }
    public ICommand CopyLogTabIdCommand { get; }
    public ICommand CreateRuleFromLogCommand { get; }
    public ICommand UndoSelectedLogCommand { get; }

    public ExecutionHistoryViewModel(
        IExecutionLogRepository logRepository,
        IRuleRepository ruleRepository,
        IAppLogger logger,
        IClipboardService? clipboardService = null,
        Func<AutomationRule, Task>? createRuleFromDraftAsync = null,
        IUndoService? undoService = null)
    {
        _logRepository = logRepository;
        _ruleRepository = ruleRepository;
        _logger = logger;
        _clipboardService = clipboardService ?? new WpfClipboardService();
        _createRuleFromDraftAsync = createRuleFromDraftAsync;
        _undoService = undoService;

        BuildStatusFilters();

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        ResetFiltersCommand = new AsyncRelayCommand(ResetFiltersAsync);
        ClearAllCommand = new AsyncRelayCommand(ClearAllAsync);
        InspectLogCommand = new AsyncRelayCommand(p => InspectLogAsync(p as RuleExecutionLog ?? SelectedLog));
        CopyLogTabIdCommand = new RelayCommand(p => CopyLogTabId(p as RuleExecutionLog ?? SelectedLog));
        CreateRuleFromLogCommand = new AsyncRelayCommand(p => CreateRuleFromLogAsync(p?.ToString() ?? "trigger"));
        UndoSelectedLogCommand = new AsyncRelayCommand(p => UndoLogAsync(p as RuleExecutionLog ?? SelectedLog));

        if (_undoService is not null)
        {
            _undoService.UndoHistoryChanged += (_, _) =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(CanUndoSelectedLog)));
        }

        LocalizationManager.LanguageChanged += (_, _) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                BuildStatusFilters();
                OnPropertyChanged(nameof(SelectedErrorDisplay));
                OnPropertyChanged(nameof(SelectedTraceSummaryDisplay));
                await LoadAsync();
            });
        };
    }

    public void SetCreateRuleHandler(Func<AutomationRule, Task> handler)
    {
        _createRuleFromDraftAsync = handler;
    }

    private void BuildStatusFilters()
    {
        var prevStatus = _selectedStatusFilter?.Status;
        StatusFilters.Clear();
        StatusFilters.Add(new StatusFilterOption { Status = null, Name = LocalizationManager.Get("Hist_AllStatuses") });
        StatusFilters.Add(new StatusFilterOption { Status = ExecutionStatus.Success, Name = LocalizationManager.GetEnumLabel(ExecutionStatus.Success) });
        StatusFilters.Add(new StatusFilterOption { Status = ExecutionStatus.Warning, Name = LocalizationManager.GetEnumLabel(ExecutionStatus.Warning) });
        StatusFilters.Add(new StatusFilterOption { Status = ExecutionStatus.Failed, Name = LocalizationManager.GetEnumLabel(ExecutionStatus.Failed) });
        StatusFilters.Add(new StatusFilterOption { Status = ExecutionStatus.Blocked, Name = LocalizationManager.GetEnumLabel(ExecutionStatus.Blocked) });
        StatusFilters.Add(new StatusFilterOption { Status = ExecutionStatus.Skipped, Name = LocalizationManager.GetEnumLabel(ExecutionStatus.Skipped) });
        _selectedStatusFilter = StatusFilters.FirstOrDefault(s => s.Status == prevStatus) ?? StatusFilters.First();
        OnPropertyChanged(nameof(SelectedStatusFilter));
    }

    private void SetLoadingDelta(int delta)
    {
        _loadingDepth = Math.Max(0, _loadingDepth + delta);
        OnPropertyChanged(nameof(IsLoading));
        OnPropertyChanged(nameof(IsHistoryEmpty));
    }

    private async Task ResetFiltersAsync()
    {
        _selectedRuleFilter = RuleFilters.FirstOrDefault();
        _selectedStatusFilter = StatusFilters.FirstOrDefault();
        OnPropertyChanged(nameof(SelectedRuleFilter));
        OnPropertyChanged(nameof(SelectedStatusFilter));
        await QueryLogsAsync();
    }

    public async Task LoadAsync()
    {
        SetLoadingDelta(1);
        try
        {
            var rules = await _ruleRepository.GetAllAsync();
            var prevRule = SelectedRuleFilter?.Id;

            RuleFilters.Clear();
            RuleFilters.Add(new RuleFilterOption { Id = null, Name = LocalizationManager.Get("Hist_AllRules") });
            foreach (var r in rules)
            {
                RuleFilters.Add(new RuleFilterOption { Id = r.Id, Name = r.Name });
            }
            _selectedRuleFilter = RuleFilters.FirstOrDefault(x => x.Id == prevRule) ?? RuleFilters.FirstOrDefault();
            OnPropertyChanged(nameof(SelectedRuleFilter));

            await QueryLogsAsync();
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(ExecutionHistoryViewModel), "Error cargando historial de ejecuciones.", ex);
        }
        finally
        {
            SetLoadingDelta(-1);
        }
    }

    public async Task QueryLogsAsync()
    {
        SetLoadingDelta(1);
        try
        {
            var items = await _logRepository.QueryAsync(
                SelectedRuleFilter?.Id,
                SelectedStatusFilter?.Status,
                limit: 500);

            Logs.Clear();
            foreach (var log in items)
            {
                Logs.Add(log);
            }
            SelectedLog = Logs.FirstOrDefault();
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(ExecutionHistoryViewModel), "Error consultando historial.", ex);
        }
        finally
        {
            SetLoadingDelta(-1);
        }
    }

    private async Task InspectLogAsync(RuleExecutionLog? log)
    {
        if (log is null) return;

        var detailVm = HistoryDetailViewModel.FromExecutionLog(log, _clipboardService, _undoService);
        var window = new HistoryDetailWindow(detailVm)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        window.ShowDialog();
        OnPropertyChanged(nameof(CanUndoSelectedLog));

        if (detailVm.PendingRuleDraft is not null && _createRuleFromDraftAsync is not null)
        {
            await _createRuleFromDraftAsync(detailVm.PendingRuleDraft);
        }
    }

    private async Task UndoLogAsync(RuleExecutionLog? log)
    {
        if (log is null || _undoService is null) return;

        var results = await _undoService.UndoForExecutionLogAsync(log.Id);
        FeedbackMessage = results.Count > 0
            ? string.Join(" | ", results.Select(r => r.Message))
            : LocalizationManager.Get("Undo_NotAvailable");
        OnPropertyChanged(nameof(CanUndoSelectedLog));
    }

    private void CopyLogTabId(RuleExecutionLog? log)
    {
        if (log is null) return;
        var tabId = !string.IsNullOrWhiteSpace(log.ResolvedContextTabId)
            ? log.ResolvedContextTabId
            : TabIdentityService.ComputeTabUniqueId(log.ContextProcessName ?? log.TriggerSource, log.ContextWindowTitle);

        _clipboardService.SetText(tabId);
        FeedbackMessage = LocalizationManager.Format("Act_TabIdCopiedFormat", tabId);
    }

    private async Task CreateRuleFromLogAsync(string mode)
    {
        var log = SelectedLog;
        if (log is null || _createRuleFromDraftAsync is null) return;

        var proc = string.IsNullOrWhiteSpace(log.ContextProcessName) ? log.TriggerSource : log.ContextProcessName;
        var tabId = !string.IsNullOrWhiteSpace(log.ResolvedContextTabId)
            ? log.ResolvedContextTabId
            : TabIdentityService.ComputeTabUniqueId(proc, log.ContextWindowTitle);

        var draft = HistoryDetailViewModel.BuildRuleDraft(
            mode,
            proc,
            log.RuleName,
            log.ContextWindowTitle ?? string.Empty,
            tabId);

        await _createRuleFromDraftAsync(draft);
    }

    private async Task ClearAllAsync()
    {
        var confirm = System.Windows.MessageBox.Show(
            LocalizationManager.Get("Hist_ConfirmClearMsg"),
            LocalizationManager.Get("Hist_ConfirmClearTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        await _logRepository.ClearAllAsync();
        Logs.Clear();
        SelectedLog = null;
        OnPropertyChanged(nameof(IsHistoryEmpty));
    }
}
