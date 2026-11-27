using System.Collections.ObjectModel;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.App.ViewModels;

public sealed class RuleSimulatorViewModel : ObservableObject
{
    private readonly IRuleSimulatorService? _simulatorService;
    private readonly IRuleDiagnosticsService? _diagnosticsService;
    private readonly IReadOnlyList<AutomationRule> _allRules;

    private AutomationRule? _targetRule;
    private int _selectedLookbackDays = 14;
    private int _activeTabIndex;
    private bool _isBusy;
    private int _sessionsInspected;
    private int _totalTriggerMatches;
    private int _wouldExecuteCount;
    private int _skippedConditionCount;
    private int _skippedCooldownCount;
    private string _simulationNotes = string.Empty;
    private bool _hasSimulationResult;

    public IReadOnlyList<int> LookbackDayOptions { get; } = new[] { 1, 7, 14, 30, 90 };
    public ObservableCollection<AutomationRule> AvailableRules { get; } = new();
    public ObservableCollection<SimulationMatchRecord> Matches { get; } = new();
    public ObservableCollection<RuleDiagnosticIssue> Diagnostics { get; } = new();

    public AutomationRule? TargetRule
    {
        get => _targetRule;
        set => SetProperty(ref _targetRule, value);
    }

    public int SelectedLookbackDays
    {
        get => _selectedLookbackDays;
        set => SetProperty(ref _selectedLookbackDays, value);
    }

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set => SetProperty(ref _activeTabIndex, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public int SessionsInspected { get => _sessionsInspected; private set => SetProperty(ref _sessionsInspected, value); }
    public int TotalTriggerMatches { get => _totalTriggerMatches; private set => SetProperty(ref _totalTriggerMatches, value); }
    public int WouldExecuteCount { get => _wouldExecuteCount; private set => SetProperty(ref _wouldExecuteCount, value); }
    public int SkippedConditionCount { get => _skippedConditionCount; private set => SetProperty(ref _skippedConditionCount, value); }
    public int SkippedCooldownCount { get => _skippedCooldownCount; private set => SetProperty(ref _skippedCooldownCount, value); }
    public string SimulationNotes { get => _simulationNotes; private set => SetProperty(ref _simulationNotes, value); }
    public bool HasSimulationResult { get => _hasSimulationResult; private set => SetProperty(ref _hasSimulationResult, value); }
    public bool HasDiagnosticsIssues => Diagnostics.Count > 0;
    public string DiagnosticsSummaryText => Diagnostics.Count == 0
        ? LocalizationManager.Get("Diag_AllClear")
        : LocalizationManager.Format("Diag_TotalIssuesFormat", Diagnostics.Count);

    public ICommand RunSimulationCommand { get; }
    public ICommand AnalyzeAllRulesCommand { get; }
    public ICommand CloseCommand { get; }

    public event EventHandler? CloseRequested;

    public RuleSimulatorViewModel(
        IRuleSimulatorService? simulatorService,
        IRuleDiagnosticsService? diagnosticsService,
        IReadOnlyList<AutomationRule> allRules,
        AutomationRule? initialRule = null,
        int defaultLookbackDays = 14,
        bool openDiagnosticsTab = false)
    {
        _simulatorService = simulatorService;
        _diagnosticsService = diagnosticsService;
        _allRules = allRules;
        _selectedLookbackDays = LookbackDayOptions.Contains(defaultLookbackDays) ? defaultLookbackDays : 14;
        _activeTabIndex = openDiagnosticsTab ? 1 : 0;

        foreach (var r in allRules)
        {
            AvailableRules.Add(r);
        }

        if (initialRule is not null)
        {
            var existing = AvailableRules.FirstOrDefault(r => r.Id == initialRule.Id);
            if (existing is null)
            {
                AvailableRules.Insert(0, initialRule);
                TargetRule = initialRule;
            }
            else
            {
                TargetRule = existing;
            }
        }
        else
        {
            TargetRule = AvailableRules.FirstOrDefault();
        }

        RunSimulationCommand = new AsyncRelayCommand(RunSimulationAsync);
        AnalyzeAllRulesCommand = new RelayCommand(RunDiagnosticsAll);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));

        RunDiagnosticsAll();
    }

    public async Task InitializeAsync()
    {
        if (ActiveTabIndex == 0 && TargetRule is not null && _simulatorService is not null)
        {
            await RunSimulationAsync();
        }
    }

    public async Task RunSimulationAsync()
    {
        if (_simulatorService is null || TargetRule is null) return;
        IsBusy = true;
        try
        {
            var result = await _simulatorService.SimulateRuleAsync(TargetRule, SelectedLookbackDays);
            SessionsInspected = result.SessionsInspected;
            TotalTriggerMatches = result.TotalTriggerMatches;
            WouldExecuteCount = result.WouldExecuteCount;
            SkippedConditionCount = result.SkippedByConditionCount;
            SkippedCooldownCount = result.SkippedByCooldownCount;
            SimulationNotes = result.Notes;
            HasSimulationResult = true;

            Matches.Clear();
            foreach (var match in result.Matches)
            {
                Matches.Add(match);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void RunDiagnosticsAll()
    {
        Diagnostics.Clear();
        if (_diagnosticsService is not null)
        {
            var rulesToCheck = AvailableRules.ToList();
            foreach (var issue in _diagnosticsService.AnalyzeRuleSet(rulesToCheck))
            {
                Diagnostics.Add(issue);
            }
        }
        OnPropertyChanged(nameof(HasDiagnosticsIssues));
        OnPropertyChanged(nameof(DiagnosticsSummaryText));
    }
}
