using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class RulePackageService : IRulePackageService
{
    private readonly IRuleRepository _ruleRepository;
    private readonly IContextProfileRepository _profileRepository;
    private readonly SecurityGuard _securityGuard;
    private readonly ISettingsService _settingsService;

    private static readonly JsonSerializerOptions PackageJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions CanonicalHashOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public RulePackageService(
        IRuleRepository ruleRepository,
        IContextProfileRepository profileRepository,
        SecurityGuard securityGuard,
        ISettingsService settingsService)
    {
        _ruleRepository = ruleRepository;
        _profileRepository = profileRepository;
        _securityGuard = securityGuard;
        _settingsService = settingsService;
    }

    public Task<ShareableRulePackage> CreateRulePackageAsync(AutomationRule rule, ContextProfile? linkedProfile = null)
    {
        var pkg = new ShareableRulePackage
        {
            PackageFormatVersion = 1,
            PackageKind = linkedProfile is null ? "Rule" : "ProfileBundle",
            PackageTitle = rule.Name,
            Author = Environment.UserName,
            Notes = rule.Description,
            ExportedAtUtc = DateTime.UtcNow,
            Rule = rule.Clone(),
            ContextProfile = linkedProfile?.Clone()
        };
        pkg.ChecksumSha256 = ComputeCanonicalSha256(pkg);
        return Task.FromResult(pkg);
    }

    public Task<ShareableRulePackage> CreateProfilePackageAsync(ContextProfile profile, IReadOnlyList<AutomationRule> rules)
    {
        var pkg = new ShareableRulePackage
        {
            PackageFormatVersion = 1,
            PackageKind = "ProfileBundle",
            PackageTitle = profile.Name,
            Author = Environment.UserName,
            Notes = profile.Description,
            ExportedAtUtc = DateTime.UtcNow,
            ContextProfile = profile.Clone(),
            LinkedRules = rules.Select(r => r.Clone()).ToList()
        };
        pkg.ChecksumSha256 = ComputeCanonicalSha256(pkg);
        return Task.FromResult(pkg);
    }

    public async Task ExportPackageAsync(ShareableRulePackage package, string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("Ruta de archivo vacía.", nameof(filePath));
        }

        package.PackageFormatVersion = 1;
        package.ExportedAtUtc = DateTime.UtcNow;
        package.ChecksumSha256 = ComputeCanonicalSha256(package);

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(package, PackageJsonOptions);
        await File.WriteAllTextAsync(filePath, json, Encoding.UTF8, ct).ConfigureAwait(false);
    }

    public async Task<(ShareableRulePackage? Package, bool ChecksumValid, PackageSecuritySummary? Security, string? Error)> InspectPackageAsync(
        string filePath,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return (null, false, null, LocalizationManager.Get("Pkg_Err_NotFound"));
        }

        try
        {
            var json = await File.ReadAllTextAsync(filePath, Encoding.UTF8, ct).ConfigureAwait(false);
            var pkg = JsonSerializer.Deserialize<ShareableRulePackage>(json, PackageJsonOptions);
            if (pkg is null || (pkg.Rule is null && pkg.ContextProfile is null && pkg.LinkedRules.Count == 0))
            {
                return (null, false, null, LocalizationManager.Get("Pkg_Err_InvalidFormat"));
            }

            bool checksumValid = VerifyChecksum(pkg);
            var security = _securityGuard.AnalyzePackageSecurity(pkg);
            return (pkg, checksumValid, security, null);
        }
        catch (Exception ex)
        {
            return (null, false, null, $"{LocalizationManager.Get("Pkg_Err_InvalidFormat")} ({ex.Message})");
        }
    }

    public async Task<PackageImportResult> ImportPackageAsync(
        string filePath,
        bool overwriteExisting = false,
        bool allowUnsafeOverride = false,
        CancellationToken ct = default)
    {
        var (pkg, checksumValid, security, error) = await InspectPackageAsync(filePath, ct).ConfigureAwait(false);
        if (pkg is null)
        {
            return new PackageImportResult
            {
                Imported = false,
                ChecksumValid = false,
                Message = error ?? LocalizationManager.Get("Pkg_Err_InvalidFormat")
            };
        }

        if (!checksumValid && !allowUnsafeOverride)
        {
            return new PackageImportResult
            {
                Imported = false,
                ChecksumValid = false,
                Message = LocalizationManager.Get("Pkg_Err_ChecksumMismatch")
            };
        }

        if (security is not null && security.ValidationErrors.Count > 0 && !allowUnsafeOverride)
        {
            return new PackageImportResult
            {
                Imported = false,
                ChecksumValid = checksumValid,
                Message = string.Join(" | ", security.ValidationErrors)
            };
        }

        int profilesImported = 0;
        int rulesImported = 0;
        bool disabledCustomCommands = false;

        if (pkg.ContextProfile is not null)
        {
            var existingProfiles = await _profileRepository.GetAllAsync(ct).ConfigureAwait(false);
            var existing = existingProfiles.FirstOrDefault(p =>
                p.Id == pkg.ContextProfile.Id ||
                string.Equals(p.Name, pkg.ContextProfile.Name, StringComparison.OrdinalIgnoreCase));

            var toSave = pkg.ContextProfile.Clone();
            toSave.UpdatedUtc = DateTime.UtcNow;
            if (existing is not null && !overwriteExisting)
            {
                toSave.Id = Guid.NewGuid();
                toSave.Name = $"{toSave.Name} (Importado)";
                toSave.IsDefault = false;
            }
            else if (existing is not null)
            {
                toSave.Id = existing.Id;
            }

            await _profileRepository.SaveAsync(toSave, ct).ConfigureAwait(false);
            profilesImported++;
        }

        var existingRules = await _ruleRepository.GetAllAsync(ct).ConfigureAwait(false);
        var incomingRules = new List<AutomationRule>();
        if (pkg.Rule is not null) incomingRules.Add(pkg.Rule);
        incomingRules.AddRange(pkg.LinkedRules);

        foreach (var rawRule in incomingRules)
        {
            var r = rawRule.Clone();
            if (!_settingsService.Current.AllowCustomCommands && ContainsCustomCommands(r))
            {
                // Keep rule disabled until user reviews or enables custom commands in settings
                r.IsEnabled = false;
                disabledCustomCommands = true;
            }
            else if (security?.HasElevatedOrDestructiveRisk == true)
            {
                r.IsEnabled = false;
            }

            var conflict = existingRules.FirstOrDefault(x => x.Id == r.Id);
            if (conflict is not null && !overwriteExisting)
            {
                r.Id = Guid.NewGuid();
                r.Name = $"{r.Name} (Importado)";
            }

            r.UpdatedUtc = DateTime.UtcNow;
            await _ruleRepository.SaveAsync(r, ct).ConfigureAwait(false);
            rulesImported++;
        }

        return new PackageImportResult
        {
            Imported = true,
            ChecksumValid = checksumValid,
            RulesImported = rulesImported,
            ProfilesImported = profilesImported,
            CustomCommandsDisabledForSafety = disabledCustomCommands,
            Message = LocalizationManager.Format("Pkg_ImportSuccess", rulesImported, profilesImported)
        };
    }

    public static string ComputeCanonicalSha256(ShareableRulePackage package)
    {
        var copy = new ShareableRulePackage
        {
            PackageFormatVersion = package.PackageFormatVersion,
            PackageKind = package.PackageKind,
            PackageTitle = package.PackageTitle,
            Author = package.Author,
            Notes = package.Notes,
            ExportedAtUtc = package.ExportedAtUtc,
            ChecksumSha256 = string.Empty,
            Rule = package.Rule?.Clone(),
            ContextProfile = package.ContextProfile?.Clone(),
            LinkedRules = package.LinkedRules.Select(r => r.Clone()).ToList()
        };

        var canonical = JsonSerializer.Serialize(copy, CanonicalHashOptions);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool VerifyChecksum(ShareableRulePackage package)
    {
        if (string.IsNullOrWhiteSpace(package.ChecksumSha256))
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(ComputeCanonicalSha256(package));
        var actual = Encoding.ASCII.GetBytes(package.ChecksumSha256.Trim().ToLowerInvariant());
        return expected.Length == actual.Length && CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    private static bool ContainsCustomCommands(AutomationRule rule)
    {
        if (rule.Actions.Any(a => a.Type == ActionType.CustomCommand) ||
            rule.FinallyActions.Any(a => a.Type == ActionType.CustomCommand))
        {
            return true;
        }

        bool HasInSteps(IEnumerable<FlowStep> steps)
        {
            foreach (var s in steps)
            {
                if (s.Action?.Type == ActionType.CustomCommand || s.FallbackAction?.Type == ActionType.CustomCommand)
                {
                    return true;
                }
                if (HasInSteps(s.ThenSteps) || HasInSteps(s.ElseSteps) || s.ParallelBranches.Any(HasInSteps))
                {
                    return true;
                }
            }
            return false;
        }

        return HasInSteps(rule.FlowSteps);
    }
}
