using System.Collections.ObjectModel;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed class WizardTemplateOption : ObservableObject
{
    private bool _isSelected;
    private readonly Func<WizardTemplateOption, bool, bool> _canChangeSelection;
    private readonly Action _onSelectionChanged;

    public WizardTemplateOption(
        RuleTemplateDefinition definition,
        Func<WizardTemplateOption, bool, bool> canChangeSelection,
        Action onSelectionChanged)
    {
        Definition = definition;
        _canChangeSelection = canChangeSelection;
        _onSelectionChanged = onSelectionChanged;
    }

    public RuleTemplateDefinition Definition { get; }
    public string Title => Definition.Title;
    public string Description => Definition.Description;
    public string CategoryLabel => Definition.CategoryLabel;
    public string PreviewText => Definition.PreviewText;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            if (!_canChangeSelection(this, value))
            {
                if (System.Windows.Application.Current?.Dispatcher is { } dispatcher)
                {
                    dispatcher.BeginInvoke(() => OnPropertyChanged(nameof(IsSelected)));
                }
                else
                {
                    OnPropertyChanged(nameof(IsSelected));
                }
                return;
            }

            _isSelected = value;
            OnPropertyChanged();
            _onSelectionChanged();
        }
    }
}

public sealed class WelcomeWizardViewModel : ObservableObject
{
    public const int MaxSelectableTemplates = 3;

    private static readonly HashSet<string> RecommendedKindKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        nameof(RuleTemplateKind.BreakReminder),
        nameof(RuleTemplateKind.VisualBreak2020),
        nameof(RuleTemplateKind.StudyMode),
        nameof(RuleTemplateKind.WelcomeBack),
        nameof(RuleTemplateKind.NightWindDown),
        nameof(RuleTemplateKind.RepoWorkspaceLaunch)
    };

    private readonly IContextProfileService _contextProfileService;
    private readonly IRuleRepository _ruleRepository;
    private readonly IAutomationEngine? _automationEngine;
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private readonly IAppLogger? _logger;

    private ContextProfile? _selectedProfile;
    private string _validationError = string.Empty;
    private bool _isBusy;

    public ObservableCollection<ContextProfile> Profiles { get; } = new();
    public ObservableCollection<WizardTemplateOption> StarterTemplates { get; } = new();

    public ContextProfile? SelectedProfile
    {
        get => _selectedProfile;
        set => SetProperty(ref _selectedProfile, value);
    }

    public string ValidationError
    {
        get => _validationError;
        private set => SetProperty(ref _validationError, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public int SelectedCount => StarterTemplates.Count(t => t.IsSelected);

    public string SelectedCountText => LocalizationManager.Format("Wiz_SelectedCountFormat", SelectedCount);

    public string CompletionSummary { get; private set; } = string.Empty;

    public event EventHandler<bool>? CloseRequested;

    public ICommand SkipCommand { get; }
    public ICommand ApplyCommand { get; }

    public WelcomeWizardViewModel(
        IContextProfileService contextProfileService,
        IRuleRepository ruleRepository,
        IAutomationEngine? automationEngine,
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        IAppLogger? logger = null)
    {
        _contextProfileService = contextProfileService;
        _ruleRepository = ruleRepository;
        _automationEngine = automationEngine;
        _settingsService = settingsService;
        _securityGuard = securityGuard;
        _logger = logger;

        var gallery = RuleTemplateFactory.GetGalleryDefinitions();
        var starterDefs = gallery
            .Where(t => RecommendedKindKeys.Contains(t.KindKey))
            .ToList();
        if (starterDefs.Count == 0)
        {
            starterDefs = gallery.Take(6).ToList();
        }

        foreach (var def in starterDefs)
        {
            StarterTemplates.Add(new WizardTemplateOption(def, CanChangeTemplateSelection, OnTemplateSelectionChanged));
        }

        if (_contextProfileService.ActiveProfile is { } currentProfile)
        {
            Profiles.Add(currentProfile);
            SelectedProfile = currentProfile;
        }

        SkipCommand = new AsyncRelayCommand(SkipAsync);
        ApplyCommand = new AsyncRelayCommand(ApplyAsync);
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        var all = await _contextProfileService.GetAllAsync(ct);
        Profiles.Clear();
        foreach (var profile in all)
        {
            Profiles.Add(profile);
        }

        var activeId = _contextProfileService.ActiveProfile?.Id;
        SelectedProfile = (activeId.HasValue ? Profiles.FirstOrDefault(p => p.Id == activeId.Value) : null)
            ?? Profiles.FirstOrDefault();
    }

    private bool CanChangeTemplateSelection(WizardTemplateOption option, bool nextValue)
    {
        if (!nextValue)
        {
            ValidationError = string.Empty;
            return true;
        }

        int currentSelected = StarterTemplates.Count(t => t != option && t.IsSelected);
        if (currentSelected >= MaxSelectableTemplates)
        {
            ValidationError = LocalizationManager.Get("Wiz_ValidationMax3");
            return false;
        }

        ValidationError = string.Empty;
        return true;
    }

    private void OnTemplateSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(SelectedCountText));
    }

    public async Task SkipAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        try
        {
            var updated = _settingsService.Current.Clone();
            updated.HasCompletedOnboarding = true;
            await _settingsService.SaveAsync(updated);
            CloseRequested?.Invoke(this, false);
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ApplyAsync()
    {
        if (IsBusy) return;
        IsBusy = true;
        ValidationError = string.Empty;
        try
        {
            if (SelectedProfile is not null)
            {
                await _contextProfileService.SetActiveProfileAsync(
                    SelectedProfile.Id,
                    isAutomatic: false,
                    reason: "Onboarding wizard");
            }

            var existingRules = await _ruleRepository.GetAllAsync();
            var existingNames = existingRules
                .Select(r => r.Name.Trim())
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            int createdCount = 0;
            foreach (var option in StarterTemplates.Where(t => t.IsSelected).Take(MaxSelectableTemplates))
            {
                if (!Enum.TryParse<RuleTemplateKind>(option.Definition.KindKey, out var kind))
                {
                    continue;
                }

                var parameters = option.Definition.Parameters
                    .ToDictionary(p => p.Key, p => p.CurrentValue ?? p.DefaultValue, StringComparer.OrdinalIgnoreCase);

                var rule = RuleTemplateFactory.Create(kind, parameters);
                if (existingNames.Contains(rule.Name.Trim()))
                {
                    continue;
                }

                var ruleCheck = _securityGuard.ValidateRule(rule);
                var cycleCheck = _securityGuard.ValidateRuleGraphCycles(rule, existingRules);
                if (!ruleCheck.IsValid || !cycleCheck.IsValid)
                {
                    _logger?.Warning(nameof(WelcomeWizardViewModel),
                        $"Starter template '{option.Title}' blocked by SecurityGuard: {ruleCheck.ErrorMessage ?? cycleCheck.ErrorMessage}");
                    continue;
                }

                await _ruleRepository.SaveAsync(rule);
                existingRules.Add(rule);
                existingNames.Add(rule.Name.Trim());
                createdCount++;
            }

            if (createdCount > 0 && _automationEngine is not null)
            {
                await _automationEngine.ReloadRulesAsync();
            }

            var updated = _settingsService.Current.Clone();
            updated.HasCompletedOnboarding = true;
            await _settingsService.SaveAsync(updated);

            var activeName = SelectedProfile?.Name ?? _contextProfileService.ActiveProfile?.Name ?? "-";
            CompletionSummary = LocalizationManager.Format("Wiz_DoneFeedbackFormat", activeName, createdCount);
            CloseRequested?.Invoke(this, true);
        }
        catch (Exception ex)
        {
            ValidationError = ex.Message;
            _logger?.Error(nameof(WelcomeWizardViewModel), "Error applying onboarding wizard.", ex);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
