using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.App.Views;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed class AutomationRuleItemViewModel : ObservableObject
{
    public AutomationRule Rule { get; }

    public Guid Id => Rule.Id;
    public string Name => Rule.Name;
    public string Description => Rule.Description;
    public int Priority => Rule.Priority;
    public string PriorityText => $"P{Rule.Priority}";
    public string TriggerSummary => Rule.Trigger.GetSummary();
    public int ActionsCount => Rule.FlowSteps.Count > 0 ? Rule.FlowSteps.Count : Rule.Actions.Count;
    public string ActionsSummary => Rule.FlowSteps.Count > 0
        ? $"{Rule.FlowSteps.Count} {(Rule.FlowSteps.Count == 1 ? LocalizationManager.Get("Auto_FlowStepSingular") : LocalizationManager.Get("Auto_FlowStepPlural"))}"
        : $"{Rule.Actions.Count} {(Rule.Actions.Count == 1 ? LocalizationManager.Get("Auto_ActionSingular") : LocalizationManager.Get("Auto_ActionPlural"))}";

    public string StateBadgeText => Rule.IsEnabled
        ? LocalizationManager.Get("Common_Active")
        : LocalizationManager.Get("Common_Inactive");

    public bool IsEnabled
    {
        get => Rule.IsEnabled;
        set
        {
            if (Rule.IsEnabled != value)
            {
                Rule.IsEnabled = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StateBadgeText));
                OnPropertyChanged(nameof(NextExecutionText));
            }
        }
    }

    public string LastExecutionText => Rule.LastExecutedUtc.HasValue
        ? Rule.LastExecutedUtc.Value.ToLocalTime().ToString("dd/MM HH:mm:ss")
        : LocalizationManager.Get("Common_Never");

    public string NextExecutionText
    {
        get
        {
            if (!Rule.IsEnabled)
            {
                return LocalizationManager.Get("Common_Disabled");
            }

            if (Rule.Trigger.Type == TriggerType.PeriodicInterval)
            {
                return LocalizationManager.Format("Trig_IntervalFormat", Rule.Trigger.IntervalMinutes);
            }

            if (Rule.Trigger.Type != TriggerType.Schedule)
            {
                return LocalizationManager.Get("Auto_ByEvent");
            }

            var next = ScheduleHelper.CalculateNextExecutionUtc(Rule.Trigger, DateTime.Now);
            return next.HasValue
                ? next.Value.ToLocalTime().ToString("dd/MM HH:mm")
                : LocalizationManager.Get("Auto_NoNextRun");
        }
    }

    public AutomationRuleItemViewModel(AutomationRule rule)
    {
        Rule = rule;
    }

    public void RefreshLocalizedTexts()
    {
        OnPropertyChanged(nameof(TriggerSummary));
        OnPropertyChanged(nameof(ActionsSummary));
        OnPropertyChanged(nameof(PriorityText));
        OnPropertyChanged(nameof(StateBadgeText));
        OnPropertyChanged(nameof(LastExecutionText));
        OnPropertyChanged(nameof(NextExecutionText));
    }
}

public sealed class AutomationsViewModel : ObservableObject
{
    private readonly IRuleRepository _ruleRepository;
    private readonly IAutomationEngine _automationEngine;
    private readonly SecurityGuard _securityGuard;
    private readonly IAppLogger _logger;
    private readonly IWindowDetector? _windowDetector;
    private readonly IVariableRepository? _variableRepository;
    private readonly IContextProfileService? _contextProfileService;
    private readonly IRuleSimulatorService? _simulatorService;
    private readonly IRuleDiagnosticsService? _diagnosticsService;
    private readonly INaturalLanguageRuleParser? _nlpParser;
    private readonly IRulePackageService? _packageService;
    private readonly IPluginService? _pluginService;
    private readonly ISettingsService? _settingsService;

    private AutomationRuleItemViewModel? _selectedRule;
    private string _feedbackMessage = string.Empty;
    private string _nlpPrompt = string.Empty;
    private bool _isLoading;

    public ObservableCollection<AutomationRuleItemViewModel> Rules { get; } = new();

    public AutomationRuleItemViewModel? SelectedRule
    {
        get => _selectedRule;
        set => SetProperty(ref _selectedRule, value);
    }

    public string FeedbackMessage
    {
        get => _feedbackMessage;
        private set => SetProperty(ref _feedbackMessage, value);
    }

    public string NlpPrompt
    {
        get => _nlpPrompt;
        set => SetProperty(ref _nlpPrompt, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set
        {
            if (SetProperty(ref _isLoading, value))
            {
                OnPropertyChanged(nameof(IsRulesEmpty));
            }
        }
    }

    public bool IsRulesEmpty => !IsLoading && Rules.Count == 0;

    public bool HasPackageService => _packageService is not null;
    public bool HasSimulatorService => _simulatorService is not null;

    public ICommand RefreshCommand { get; }
    public ICommand CreateRuleCommand { get; }
    public ICommand CreateFromTemplateCommand { get; }
    public ICommand OpenTemplateGalleryCommand { get; }
    public ICommand GenerateRuleFromNlpCommand { get; }
    public ICommand OpenDiagnosticsCommand { get; }
    public ICommand SimulateRuleCommand { get; }
    public ICommand ExportPackageCommand { get; }
    public ICommand ImportPackageCommand { get; }
    public ICommand EditRuleCommand { get; }
    public ICommand DuplicateRuleCommand { get; }
    public ICommand DeleteRuleCommand { get; }
    public ICommand ToggleRuleCommand { get; }
    public ICommand TestRuleCommand { get; }

    public AutomationsViewModel(
        IRuleRepository ruleRepository,
        IAutomationEngine automationEngine,
        SecurityGuard securityGuard,
        IAppLogger logger,
        IWindowDetector? windowDetector = null,
        IVariableRepository? variableRepository = null,
        IContextProfileService? contextProfileService = null,
        IRuleSimulatorService? simulatorService = null,
        IRuleDiagnosticsService? diagnosticsService = null,
        INaturalLanguageRuleParser? nlpParser = null,
        IRulePackageService? packageService = null,
        IPluginService? pluginService = null,
        ISettingsService? settingsService = null)
    {
        _ruleRepository = ruleRepository;
        _automationEngine = automationEngine;
        _securityGuard = securityGuard;
        _logger = logger;
        _windowDetector = windowDetector;
        _variableRepository = variableRepository;
        _contextProfileService = contextProfileService;
        _simulatorService = simulatorService;
        _diagnosticsService = diagnosticsService ?? new RuleDiagnosticsService(securityGuard);
        _nlpParser = nlpParser;
        _packageService = packageService;
        _pluginService = pluginService;
        _settingsService = settingsService;

        RefreshCommand = new AsyncRelayCommand(LoadAsync);
        CreateRuleCommand = new AsyncRelayCommand(CreateRuleAsync);
        CreateFromTemplateCommand = new AsyncRelayCommand(p => CreateFromTemplateAsync(p?.ToString()));
        OpenTemplateGalleryCommand = new AsyncRelayCommand(OpenTemplateGalleryAsync);
        GenerateRuleFromNlpCommand = new AsyncRelayCommand(GenerateRuleFromNlpAsync);
        OpenDiagnosticsCommand = new AsyncRelayCommand(() => OpenSimulatorWindowAsync(null, openDiagnostics: true));
        SimulateRuleCommand = new AsyncRelayCommand(p => OpenSimulatorWindowAsync((p as AutomationRuleItemViewModel ?? SelectedRule)?.Rule, openDiagnostics: false));
        ExportPackageCommand = new AsyncRelayCommand(p => ExportPackageAsync(p as AutomationRuleItemViewModel ?? SelectedRule));
        ImportPackageCommand = new AsyncRelayCommand(ImportPackageAsync);
        EditRuleCommand = new AsyncRelayCommand(p => EditRuleAsync(p as AutomationRuleItemViewModel ?? SelectedRule));
        DuplicateRuleCommand = new AsyncRelayCommand(p => DuplicateRuleAsync(p as AutomationRuleItemViewModel ?? SelectedRule));
        DeleteRuleCommand = new AsyncRelayCommand(p => DeleteRuleAsync(p as AutomationRuleItemViewModel ?? SelectedRule));
        ToggleRuleCommand = new AsyncRelayCommand(p => ToggleRuleAsync(p as AutomationRuleItemViewModel ?? SelectedRule));
        TestRuleCommand = new AsyncRelayCommand(p => TestRuleAsync(p as AutomationRuleItemViewModel ?? SelectedRule));

        LocalizationManager.LanguageChanged += (_, _) =>
        {
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                foreach (var item in Rules)
                {
                    item.RefreshLocalizedTexts();
                }
                FeedbackMessage = string.Empty;
            });
        };
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var rules = await _ruleRepository.GetAllAsync();
            Rules.Clear();
            foreach (var r in rules)
            {
                Rules.Add(new AutomationRuleItemViewModel(r));
            }
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(AutomationsViewModel), "Error cargando reglas.", ex);
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsRulesEmpty));
        }
    }

    public Task OpenRuleEditorWithDraftAsync(AutomationRule draft)
        => OpenEditorForNewRuleAsync(draft);

    private async Task CreateRuleAsync()
    {
        var draft = new AutomationRule
        {
            Name = LocalizationManager.Get("Auto_NewRuleDefaultName"),
            IsEnabled = true,
            CooldownSeconds = 30
        };

        await OpenEditorForNewRuleAsync(draft);
    }

    private async Task CreateFromTemplateAsync(string? templateKey)
    {
        if (!Enum.TryParse<RuleTemplateKind>(templateKey, out var kind))
        {
            return;
        }

        var draft = RuleTemplateFactory.Create(kind);
        await OpenEditorForNewRuleAsync(draft);
    }

    private async Task OpenEditorForNewRuleAsync(AutomationRule draft)
    {
        var allRules = await _ruleRepository.GetAllAsync();
        var profiles = _contextProfileService is not null
            ? await _contextProfileService.GetAllAsync()
            : Array.Empty<ContextProfile>();
        var editorVm = new RuleEditorViewModel(
            draft,
            _securityGuard,
            _windowDetector,
            allRules,
            profiles,
            _diagnosticsService,
            _simulatorService,
            _nlpParser,
            _pluginService);
        var window = new RuleEditorWindow(editorVm)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        if (window.ShowDialog() == true)
        {
            var savedRule = editorVm.BuildRule();
            await _ruleRepository.SaveAsync(savedRule);
            await _automationEngine.ReloadRulesAsync();
            await LoadAsync();
            FeedbackMessage = LocalizationManager.Format("Auto_RuleCreated", savedRule.Name);
        }
    }

    private async Task EditRuleAsync(AutomationRuleItemViewModel? item)
    {
        if (item is null) return;

        var allRules = await _ruleRepository.GetAllAsync();
        var profiles = _contextProfileService is not null
            ? await _contextProfileService.GetAllAsync()
            : Array.Empty<ContextProfile>();
        var editorVm = new RuleEditorViewModel(
            item.Rule.Clone(),
            _securityGuard,
            _windowDetector,
            allRules,
            profiles,
            _diagnosticsService,
            _simulatorService,
            _nlpParser,
            _pluginService);
        var window = new RuleEditorWindow(editorVm)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };

        if (window.ShowDialog() == true)
        {
            var updated = editorVm.BuildRule();
            await _ruleRepository.SaveAsync(updated);
            await _automationEngine.ReloadRulesAsync();
            await LoadAsync();
            FeedbackMessage = LocalizationManager.Format("Auto_RuleUpdated", updated.Name);
        }
    }

    private async Task OpenTemplateGalleryAsync()
    {
        var vm = new TemplateGalleryViewModel();
        var win = new TemplateGalleryWindow(vm)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        if (win.ShowDialog() == true && vm.CreatedRule is not null)
        {
            await OpenEditorForNewRuleAsync(vm.CreatedRule);
        }
    }

    private async Task GenerateRuleFromNlpAsync()
    {
        if (string.IsNullOrWhiteSpace(NlpPrompt))
        {
            FeedbackMessage = LocalizationManager.Get("Nlp_PromptRequired");
            return;
        }

        try
        {
            var profiles = _contextProfileService is not null
                ? await _contextProfileService.GetAllAsync()
                : Array.Empty<ContextProfile>();

            NaturalLanguageParseResult result;
            if (_nlpParser is not null)
            {
                result = await _nlpParser.ParseAsync(NlpPrompt, profiles);
            }
            else
            {
                FeedbackMessage = LocalizationManager.Get("Nlp_PromptRequired");
                return;
            }

            result.DraftRule.IsEnabled = false;
            FeedbackMessage = LocalizationManager.Format("Nlp_GeneratedConfidenceFormat", result.ConfidencePercent);
            NlpPrompt = string.Empty;
            await OpenEditorForNewRuleAsync(result.DraftRule);
        }
        catch (Exception ex)
        {
            FeedbackMessage = ex.Message;
        }
    }

    private async Task OpenSimulatorWindowAsync(AutomationRule? targetRule, bool openDiagnostics)
    {
        var allRules = await _ruleRepository.GetAllAsync();
        int days = _settingsService?.Current.DryRunDefaultDays ?? 14;
        var simVm = new RuleSimulatorViewModel(
            _simulatorService,
            _diagnosticsService,
            allRules,
            targetRule ?? SelectedRule?.Rule ?? allRules.FirstOrDefault(),
            days,
            openDiagnosticsTab: openDiagnostics);
        var win = new RuleSimulatorWindow(simVm)
        {
            Owner = System.Windows.Application.Current?.MainWindow
        };
        win.ShowDialog();
    }

    private async Task ExportPackageAsync(AutomationRuleItemViewModel? item)
    {
        if (_packageService is null || item is null) return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = LocalizationManager.Get("Pkg_ExportBtn"),
            Filter = "ChronoRule Package (*.crpkg)|*.crpkg",
            FileName = $"{SanitizeFileName(item.Name)}.crpkg"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var pkg = await _packageService.CreateRulePackageAsync(item.Rule);
            await _packageService.ExportPackageAsync(pkg, dialog.FileName);
            FeedbackMessage = LocalizationManager.Format("Pkg_ExportedOkFormat", dialog.FileName);
        }
        catch (Exception ex)
        {
            FeedbackMessage = LocalizationManager.Format("Pkg_ErrorFormat", ex.Message);
        }
    }

    private async Task ImportPackageAsync()
    {
        if (_packageService is null) return;

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = LocalizationManager.Get("Pkg_ImportBtn"),
            Filter = "ChronoRule Package (*.crpkg)|*.crpkg"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var (pkg, valid, sec, err) = await _packageService.InspectPackageAsync(dialog.FileName);
            if (pkg is null || sec is null)
            {
                FeedbackMessage = LocalizationManager.Format("Pkg_ErrorFormat", err ?? "Invalid package");
                return;
            }

            var previewVm = new PackageImportPreviewViewModel(pkg, valid, sec);
            var previewWin = new PackageImportPreviewWindow(previewVm)
            {
                Owner = System.Windows.Application.Current?.MainWindow
            };

            if (previewWin.ShowDialog() != true) return;

            var result = await _packageService.ImportPackageAsync(
                dialog.FileName,
                previewVm.OverwriteExisting,
                previewVm.AllowUnsafeOverride);

            if (result.Imported)
            {
                await _automationEngine.ReloadRulesAsync();
                await LoadAsync();
            }
            FeedbackMessage = result.Message;
        }
        catch (Exception ex)
        {
            FeedbackMessage = LocalizationManager.Format("Pkg_ErrorFormat", ex.Message);
        }
    }

    private static string SanitizeFileName(string raw)
    {
        var clean = string.Concat(raw.Select(ch => System.IO.Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)).Trim();
        return string.IsNullOrWhiteSpace(clean) ? "regla-chronorule" : clean;
    }

    private async Task DuplicateRuleAsync(AutomationRuleItemViewModel? item)
    {
        if (item is null) return;

        var copy = item.Rule.Clone();
        copy.Id = Guid.NewGuid();
        copy.Name = item.Rule.Name + LocalizationManager.Get("Auto_CopySuffix");
        copy.LastExecutedUtc = null;
        copy.NextScheduledExecutionUtc = null;
        copy.CreatedUtc = DateTime.UtcNow;
        copy.UpdatedUtc = DateTime.UtcNow;

        await _ruleRepository.SaveAsync(copy);
        await _automationEngine.ReloadRulesAsync();
        await LoadAsync();
        FeedbackMessage = LocalizationManager.Format("Auto_RuleDuplicated", copy.Name);
    }

    private async Task DeleteRuleAsync(AutomationRuleItemViewModel? item)
    {
        if (item is null) return;

        var confirm = System.Windows.MessageBox.Show(
            LocalizationManager.Format("Auto_ConfirmDeleteMsg", item.Name),
            LocalizationManager.Get("Auto_ConfirmDeleteTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        await _ruleRepository.DeleteAsync(item.Id);
        if (_variableRepository is not null)
        {
            await _variableRepository.DeleteByRuleAsync(item.Id);
        }
        await _automationEngine.ReloadRulesAsync();
        await LoadAsync();
        FeedbackMessage = LocalizationManager.Format("Auto_RuleDeleted", item.Name);
    }

    private async Task ToggleRuleAsync(AutomationRuleItemViewModel? item)
    {
        if (item is null) return;

        item.IsEnabled = !item.IsEnabled;
        await _ruleRepository.SaveAsync(item.Rule);
        await _automationEngine.ReloadRulesAsync();
        FeedbackMessage = LocalizationManager.Format(
            item.IsEnabled ? "Auto_RuleToggledOn" : "Auto_RuleToggledOff",
            item.Name);
    }

    private async Task TestRuleAsync(AutomationRuleItemViewModel? item)
    {
        if (item is null) return;

        try
        {
            var log = await _automationEngine.ExecuteRuleManuallyAsync(item.Id);
            await LoadAsync();
            var statusLabel = LocalizationManager.GetEnumLabel(log.Status);
            FeedbackMessage = LocalizationManager.Format(
                "Auto_TestResultFormat",
                item.Name,
                statusLabel,
                log.ResultMessage.Replace(Environment.NewLine, " | "));
        }
        catch (Exception ex)
        {
            FeedbackMessage = LocalizationManager.Format("Auto_TestErrorFormat", ex.Message);
            _logger.Error(nameof(AutomationsViewModel), $"Error en prueba manual de regla {item.Id}.", ex);
        }
    }
}
