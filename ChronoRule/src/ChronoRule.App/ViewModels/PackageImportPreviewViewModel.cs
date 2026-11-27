using System.Collections.ObjectModel;
using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.App.ViewModels;

public sealed class PackageImportPreviewViewModel : ObservableObject
{
    private bool _overwriteExisting;
    private bool _allowUnsafeOverride;

    public ShareableRulePackage Package { get; }
    public bool ChecksumValid { get; }
    public PackageSecuritySummary Security { get; }

    public string PackageTitle => string.IsNullOrWhiteSpace(Package.PackageTitle)
        ? Package.Rule?.Name ?? Package.ContextProfile?.Name ?? "ChronoRule Package"
        : Package.PackageTitle;

    public string PackageMetaText => LocalizationManager.Format(
        "Pkg_MetaFormat",
        Package.PackageKind,
        string.IsNullOrWhiteSpace(Package.Author) ? LocalizationManager.Get("Common_Unknown") : Package.Author,
        Package.ExportedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm"),
        Security.TotalRuleCount,
        Security.TotalActionCount);

    public string ChecksumBadgeText => ChecksumValid
        ? LocalizationManager.Get("Pkg_ChecksumValid")
        : LocalizationManager.Get("Pkg_ChecksumInvalid");

    public string MaxRiskText => LocalizationManager.Format(
        "Pkg_MaxRiskFormat",
        LocalizationManager.GetEnumLabel(Security.MaxRiskLevel));

    public string CountersText => LocalizationManager.Format(
        "Pkg_CountersFormat",
        Security.CustomCommandCount,
        Security.FileOperationCount,
        Security.NetworkChangeCount,
        Security.SystemPowerCount,
        Security.PluginActionCount);

    public ObservableCollection<string> Findings { get; } = new();
    public ObservableCollection<string> ValidationErrors { get; } = new();
    public bool HasFindings => Findings.Count > 0;
    public bool HasValidationErrors => ValidationErrors.Count > 0;
    public bool CanImport => (ChecksumValid || AllowUnsafeOverride) && ValidationErrors.Count == 0;

    public bool OverwriteExisting
    {
        get => _overwriteExisting;
        set => SetProperty(ref _overwriteExisting, value);
    }

    public bool AllowUnsafeOverride
    {
        get => _allowUnsafeOverride;
        set
        {
            if (SetProperty(ref _allowUnsafeOverride, value))
            {
                OnPropertyChanged(nameof(CanImport));
            }
        }
    }

    public bool ShowUnsafeOverrideOption => !ChecksumValid;

    public ICommand ImportCommand { get; }
    public ICommand CancelCommand { get; }
    public event EventHandler<bool>? CloseRequested;

    public PackageImportPreviewViewModel(
        ShareableRulePackage package,
        bool checksumValid,
        PackageSecuritySummary security)
    {
        Package = package;
        ChecksumValid = checksumValid;
        Security = security;

        foreach (var f in security.Findings) Findings.Add(f);
        foreach (var err in security.ValidationErrors) ValidationErrors.Add(err);

        ImportCommand = new RelayCommand(() => CloseRequested?.Invoke(this, true), () => CanImport);
        CancelCommand = new RelayCommand(() => CloseRequested?.Invoke(this, false));
    }
}
