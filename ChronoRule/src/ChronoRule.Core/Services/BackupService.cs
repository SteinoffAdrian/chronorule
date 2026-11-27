using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class BackupService : IBackupService
{
    private readonly ICategoryRepository _categoryRepository;
    private readonly IActivityRepository _activityRepository;
    private readonly IRuleRepository _ruleRepository;
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private readonly IAppLogger _logger;
    private readonly IVariableRepository? _variableRepository;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public string BackupsDirectory => Path.Combine(_settingsService.Current.StorageDirectory, "Backups");

    public BackupService(
        ICategoryRepository categoryRepository,
        IActivityRepository activityRepository,
        IRuleRepository ruleRepository,
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        IAppLogger logger,
        IVariableRepository? variableRepository = null)
    {
        _categoryRepository = categoryRepository;
        _activityRepository = activityRepository;
        _ruleRepository = ruleRepository;
        _settingsService = settingsService;
        _securityGuard = securityGuard;
        _logger = logger;
        _variableRepository = variableRepository;
    }

    public async Task<string> CreateBackupAsync(
        string? destinationPath = null,
        string? passphrase = null,
        bool includeHistory = true,
        CancellationToken ct = default)
    {
        Directory.CreateDirectory(BackupsDirectory);

        var bundle = await BuildBundleAsync(includeHistory, ct).ConfigureAwait(false);
        var bundleBytes = JsonSerializer.SerializeToUtf8Bytes(bundle, JsonOptions);
        var checksum = DataProtectionHelper.ComputeSha256Hex(bundleBytes);
        bundle.ChecksumSha256 = checksum;

        string ext = string.IsNullOrWhiteSpace(passphrase) ? ".crbak" : ".crbak";
        string targetPath = string.IsNullOrWhiteSpace(destinationPath)
            ? Path.Combine(BackupsDirectory, $"chronorule-backup-{DateTime.Now:yyyyMMdd-HHmmss}{ext}")
            : destinationPath;

        var parent = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }

        EncryptedBackupEnvelope envelope;
        if (!string.IsNullOrWhiteSpace(passphrase))
        {
            var (salt, nonce, tag, cipher) = DataProtectionHelper.EncryptAesGcm(bundleBytes, passphrase);
            envelope = new EncryptedBackupEnvelope
            {
                IsEncrypted = true,
                CreatedAtUtc = bundle.ExportedAtUtc,
                MachineName = bundle.MachineName,
                ChecksumSha256 = checksum,
                SaltBase64 = Convert.ToBase64String(salt),
                NonceBase64 = Convert.ToBase64String(nonce),
                TagBase64 = Convert.ToBase64String(tag),
                PayloadBase64 = Convert.ToBase64String(cipher)
            };
        }
        else
        {
            envelope = new EncryptedBackupEnvelope
            {
                IsEncrypted = false,
                CreatedAtUtc = bundle.ExportedAtUtc,
                MachineName = bundle.MachineName,
                ChecksumSha256 = checksum,
                PayloadBase64 = Convert.ToBase64String(bundleBytes)
            };
        }

        var envelopeJson = JsonSerializer.Serialize(envelope, JsonOptions);
        await File.WriteAllTextAsync(targetPath, envelopeJson, Encoding.UTF8, ct).ConfigureAwait(false);

        EnforceBackupRetention();
        _logger.Info(nameof(BackupService), $"Copia de seguridad creada en {targetPath}.");
        return targetPath;
    }

    public async Task<BackupPreview> PreviewBackupAsync(string filePath, string? passphrase = null, CancellationToken ct = default)
    {
        var (bundle, isEncrypted, requiresPassphrase, checksumValid) = await LoadBackupBundleAsync(filePath, passphrase, allowMetadataOnlyIfEncrypted: true, ct).ConfigureAwait(false);

        if (requiresPassphrase)
        {
            return new BackupPreview
            {
                FilePath = filePath,
                FormatVersion = 4,
                IsEncrypted = true,
                RequiresPassphrase = true,
                IsChecksumValid = false,
                CreatedAtUtc = bundle.ExportedAtUtc,
                MachineName = bundle.MachineName
            };
        }

        var warnings = new List<string>();
        foreach (var rule in bundle.Rules)
        {
            foreach (var action in EnumerateAllActions(rule))
            {
                if (action.Type == ActionType.CustomCommand)
                {
                    warnings.Add($"{rule.Name}: CustomCommand");
                }
                else if (action.Type is ActionType.CloseApplication or ActionType.CloseWindowByTitle)
                {
                    warnings.Add($"{rule.Name}: {action.Type}");
                }
            }
        }

        return new BackupPreview
        {
            FilePath = filePath,
            FormatVersion = bundle.FormatVersion,
            IsEncrypted = isEncrypted,
            RequiresPassphrase = false,
            IsChecksumValid = checksumValid,
            CreatedAtUtc = bundle.ExportedAtUtc,
            MachineName = bundle.MachineName,
            CategoryCount = bundle.Categories.Count,
            AppMappingCount = bundle.AppMappings.Count,
            RuleCount = bundle.Rules.Count,
            DailySummaryCount = bundle.DailySummaries.Count,
            SessionCount = bundle.RecentSessions.Count,
            HasSettings = bundle.Settings is not null,
            SecurityWarnings = warnings,
            RuleNames = bundle.Rules.Select(r => r.Name).ToList()
        };
    }

    public async Task<BackupRestoreResult> RestoreBackupAsync(
        string filePath,
        string? passphrase = null,
        bool restoreHistory = true,
        bool overwriteRules = false,
        CancellationToken ct = default)
    {
        var (bundle, _, requiresPassphrase, checksumValid) = await LoadBackupBundleAsync(filePath, passphrase, allowMetadataOnlyIfEncrypted: false, ct).ConfigureAwait(false);
        if (requiresPassphrase)
        {
            throw new CryptographicException(LocalizationManager.Get("Bak_PassphraseRequired"));
        }
        if (!checksumValid)
        {
            throw new InvalidDataException(LocalizationManager.Get("Bak_InvalidChecksum"));
        }

        // Create safety rollback backup before overwriting anything
        var safetyPath = Path.Combine(BackupsDirectory, $"pre-restore-safety-{DateTime.Now:yyyyMMdd-HHmmss}.crbak");
        await CreateBackupAsync(safetyPath, passphrase: null, includeHistory: restoreHistory, ct: ct).ConfigureAwait(false);

        var result = new BackupRestoreResult
        {
            PreRestoreSafetyBackupPath = safetyPath
        };

        foreach (var cat in bundle.Categories)
        {
            if (string.IsNullOrWhiteSpace(cat.Name)) continue;
            var existing = await _categoryRepository.GetByNameAsync(cat.Name, ct).ConfigureAwait(false);
            if (existing is null)
            {
                await _categoryRepository.CreateAsync(new Category
                {
                    Name = cat.Name.Trim(),
                    ColorHex = string.IsNullOrWhiteSpace(cat.ColorHex) ? "#64748B" : cat.ColorHex,
                    IsDefault = false,
                    SortOrder = cat.SortOrder
                }, ct).ConfigureAwait(false);
                result.RestoredCategories++;
            }
        }

        var allCats = await _categoryRepository.GetAllAsync(ct).ConfigureAwait(false);
        var defaultCat = allCats.FirstOrDefault(c => c.IsDefault) ?? allCats.First();

        foreach (var map in bundle.AppMappings)
        {
            if (string.IsNullOrWhiteSpace(map.ProcessName)) continue;
            var targetCat = allCats.FirstOrDefault(c => string.Equals(c.Name, map.CategoryName, StringComparison.OrdinalIgnoreCase)) ?? defaultCat;
            var app = await _activityRepository.UpsertApplicationAsync(map.ProcessName, map.DisplayName, string.Empty, targetCat.Id, ct).ConfigureAwait(false);
            await _activityRepository.UpdateApplicationCategoryAsync(app.Id, targetCat.Id, ct).ConfigureAwait(false);
            await _activityRepository.SetApplicationExcludedAsync(app.Id, map.IsExcluded, ct).ConfigureAwait(false);
            result.RestoredMappings++;
        }

        foreach (var rule in bundle.Rules)
        {
            var validation = _securityGuard.ValidateRule(rule);
            if (!validation.IsValid)
            {
                result.SkippedRules++;
                continue;
            }

            var existingRule = await _ruleRepository.GetByIdAsync(rule.Id, ct).ConfigureAwait(false);
            if (existingRule is not null && !overwriteRules)
            {
                rule.Id = Guid.NewGuid();
            }

            await _ruleRepository.SaveAsync(rule, ct).ConfigureAwait(false);
            result.RestoredRules++;
        }

        if (_variableRepository is not null && bundle.Variables.Count > 0)
        {
            foreach (var v in bundle.Variables)
            {
                if (string.IsNullOrWhiteSpace(v.Key)) continue;
                await _variableRepository.UpsertAsync(v, ct).ConfigureAwait(false);
            }
        }

        if (restoreHistory)
        {
            if (bundle.DailySummaries.Count > 0)
            {
                result.RestoredSummaryRows = await _activityRepository.MergeDailySummariesAsync(bundle.DailySummaries, ct).ConfigureAwait(false);
            }
            if (bundle.RecentSessions.Count > 0)
            {
                result.RestoredSessions = await _activityRepository.MergeSessionsAsync(bundle.RecentSessions, ct).ConfigureAwait(false);
            }
        }

        if (bundle.Settings is not null)
        {
            bundle.Settings.StorageDirectory = _settingsService.Current.StorageDirectory;
            bundle.Settings.AllowCustomCommands = _settingsService.Current.AllowCustomCommands;
            bundle.Settings.SyncFolderPath = _settingsService.Current.SyncFolderPath;
            await _settingsService.SaveAsync(bundle.Settings, ct).ConfigureAwait(false);
            result.SettingsRestored = true;
        }

        _logger.Info(nameof(BackupService), $"Backup restaurado: {result.RestoredRules} reglas, {result.RestoredSummaryRows} resúmenes diarios.");
        return result;
    }

    public async Task<SyncResult> SyncWithFolderAsync(string syncFolderPath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(syncFolderPath))
        {
            throw new ArgumentException("La carpeta de sincronización está vacía.", nameof(syncFolderPath));
        }

        Directory.CreateDirectory(syncFolderPath);
        var result = new SyncResult { SyncFolderPath = syncFolderPath };

        // 1. Import updates from peer machines first (*.sync.json whose MachineName != local machine)
        var localMachine = Environment.MachineName;
        foreach (var peerFile in Directory.EnumerateFiles(syncFolderPath, "chronorule-sync-*.json"))
        {
            try
            {
                var json = await File.ReadAllTextAsync(peerFile, ct).ConfigureAwait(false);
                var peerBundle = JsonSerializer.Deserialize<ExportBundle>(json, JsonOptions);
                if (peerBundle is null || string.Equals(peerBundle.MachineName, localMachine, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var cat in peerBundle.Categories)
                {
                    if (string.IsNullOrWhiteSpace(cat.Name)) continue;
                    if (await _categoryRepository.GetByNameAsync(cat.Name, ct).ConfigureAwait(false) is null)
                    {
                        await _categoryRepository.CreateAsync(new Category
                        {
                            Name = cat.Name.Trim(),
                            ColorHex = string.IsNullOrWhiteSpace(cat.ColorHex) ? "#64748B" : cat.ColorHex,
                            SortOrder = cat.SortOrder
                        }, ct).ConfigureAwait(false);
                        result.MergedCategories++;
                    }
                }

                var allCats = await _categoryRepository.GetAllAsync(ct).ConfigureAwait(false);
                var defaultCat = allCats.FirstOrDefault(c => c.IsDefault) ?? allCats.First();

                foreach (var map in peerBundle.AppMappings)
                {
                    if (string.IsNullOrWhiteSpace(map.ProcessName)) continue;
                    var targetCat = allCats.FirstOrDefault(c => string.Equals(c.Name, map.CategoryName, StringComparison.OrdinalIgnoreCase)) ?? defaultCat;
                    await _activityRepository.UpsertApplicationAsync(map.ProcessName, map.DisplayName, string.Empty, targetCat.Id, ct).ConfigureAwait(false);
                    result.MergedMappings++;
                }

                foreach (var peerRule in peerBundle.Rules)
                {
                    if (!_securityGuard.ValidateRule(peerRule).IsValid) continue;
                    var localRule = await _ruleRepository.GetByIdAsync(peerRule.Id, ct).ConfigureAwait(false);
                    if (localRule is null || peerRule.UpdatedUtc > localRule.UpdatedUtc)
                    {
                        await _ruleRepository.SaveAsync(peerRule, ct).ConfigureAwait(false);
                        result.ImportedRules++;
                    }
                }

                if (peerBundle.DailySummaries.Count > 0)
                {
                    result.MergedSummaryRows += await _activityRepository.MergeDailySummariesAsync(peerBundle.DailySummaries, ct).ConfigureAwait(false);
                }

                if (_variableRepository is not null && peerBundle.Variables.Count > 0)
                {
                    foreach (var v in peerBundle.Variables)
                    {
                        if (string.IsNullOrWhiteSpace(v.Key)) continue;
                        var existing = await _variableRepository.GetByCompositeKeyAsync(
                            AutomationVariable.BuildCompositeId(v.Scope, v.RuleId, v.Key), ct).ConfigureAwait(false);
                        if (existing is null || v.UpdatedUtc > existing.UpdatedUtc)
                        {
                            await _variableRepository.UpsertAsync(v, ct).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(nameof(BackupService), $"Error leyendo archivo de sincronización '{peerFile}': {ex.Message}");
            }
        }

        // 2. Publish this machine's authoritative snapshot for the other PC
        var localBundle = await BuildBundleAsync(includeHistory: true, ct).ConfigureAwait(false);
        // Never leak raw session titles into shared sync folders
        localBundle.RecentSessions.Clear();
        var safeMachineName = SanitizeFileName(localMachine);
        var localSyncPath = Path.Combine(syncFolderPath, $"chronorule-sync-{safeMachineName}.json");
        var outJson = JsonSerializer.Serialize(localBundle, JsonOptions);
        await File.WriteAllTextAsync(localSyncPath, outJson, Encoding.UTF8, ct).ConfigureAwait(false);
        result.ExportedRules = localBundle.Rules.Count;

        _logger.Info(nameof(BackupService),
            $"Sincronización completada en '{syncFolderPath}': {result.ImportedRules} reglas importadas, {result.ExportedRules} publicadas.");
        return result;
    }

    public async Task<bool> RunScheduledBackupIfDueAsync(CancellationToken ct = default)
    {
        var settings = _settingsService.Current;
        if (!settings.AutoBackupEnabled)
        {
            return false;
        }

        Directory.CreateDirectory(BackupsDirectory);
        var latestBackup = Directory.EnumerateFiles(BackupsDirectory, "chronorule-backup-*.crbak")
            .Select(f => new FileInfo(f))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .FirstOrDefault();

        var interval = TimeSpan.FromHours(Math.Clamp(settings.AutoBackupIntervalHours, 1, 720));
        if (latestBackup is not null && (DateTime.UtcNow - latestBackup.LastWriteTimeUtc) < interval)
        {
            return false;
        }

        await CreateBackupAsync(destinationPath: null, passphrase: null, includeHistory: settings.IncludeHistoryInBackup, ct: ct).ConfigureAwait(false);
        return true;
    }

    private async Task<ExportBundle> BuildBundleAsync(bool includeHistory, CancellationToken ct)
    {
        var categories = await _categoryRepository.GetAllAsync(ct).ConfigureAwait(false);
        var apps = await _activityRepository.GetApplicationsAsync(ct).ConfigureAwait(false);
        var rules = await _ruleRepository.GetAllAsync(ct).ConfigureAwait(false);

        var variables = _variableRepository is not null
            ? await _variableRepository.GetAllAsync(ct).ConfigureAwait(false)
            : new List<AutomationVariable>();

        var bundle = new ExportBundle
        {
            FormatVersion = 5,
            ExportedAtUtc = DateTime.UtcNow,
            MachineName = Environment.MachineName,
            Settings = _settingsService.Current,
            Categories = categories,
            AppMappings = apps
                .Where(a => !string.Equals(a.ProcessName, "__idle__", StringComparison.OrdinalIgnoreCase))
                .Select(a => new AppCategoryMappingExport
                {
                    ProcessName = a.ProcessName,
                    DisplayName = a.DisplayName,
                    CategoryName = a.CategoryName,
                    IsExcluded = a.IsExcluded
                })
                .ToList(),
            Rules = rules,
            Variables = variables
        };

        if (includeHistory)
        {
            bundle.DailySummaries = await _activityRepository.ExportDailySummariesAsync(3650, ct).ConfigureAwait(false);
            bundle.RecentSessions = await _activityRepository.ExportRecentSessionsAsync(30, 3000, ct).ConfigureAwait(false);
        }

        return bundle;
    }

    private static IEnumerable<ActionConfig> EnumerateAllActions(AutomationRule rule)
    {
        foreach (var a in rule.Actions) yield return a;
        foreach (var a in rule.FinallyActions) yield return a;
        foreach (var a in EnumerateStepActions(rule.FlowSteps)) yield return a;
    }

    private static IEnumerable<ActionConfig> EnumerateStepActions(IEnumerable<FlowStep> steps)
    {
        foreach (var step in steps)
        {
            if (step.Action is not null) yield return step.Action;
            if (step.FallbackAction is not null) yield return step.FallbackAction;
            foreach (var a in EnumerateStepActions(step.ThenSteps)) yield return a;
            foreach (var a in EnumerateStepActions(step.ElseSteps)) yield return a;
            foreach (var branch in step.ParallelBranches)
            {
                foreach (var a in EnumerateStepActions(branch)) yield return a;
            }
        }
    }

    private async Task<(ExportBundle Bundle, bool IsEncrypted, bool RequiresPassphrase, bool ChecksumValid)> LoadBackupBundleAsync(
        string filePath,
        string? passphrase,
        bool allowMetadataOnlyIfEncrypted,
        CancellationToken ct)
    {
        var rawText = await File.ReadAllTextAsync(filePath, ct).ConfigureAwait(false);

        // Support encrypted/enveloped .crbak or legacy plain ExportBundle .json
        if (rawText.Contains("\"CHRONORULE_BAK_V4\"", StringComparison.Ordinal))
        {
            var env = JsonSerializer.Deserialize<EncryptedBackupEnvelope>(rawText, JsonOptions)
                ?? throw new InvalidDataException("Formato de copia de seguridad inválido.");

            if (env.IsEncrypted)
            {
                if (string.IsNullOrWhiteSpace(passphrase))
                {
                    if (allowMetadataOnlyIfEncrypted)
                    {
                        return (new ExportBundle { ExportedAtUtc = env.CreatedAtUtc, MachineName = env.MachineName }, true, true, false);
                    }
                    return (new ExportBundle(), true, true, false);
                }

                var plainBytes = DataProtectionHelper.DecryptAesGcm(
                    Convert.FromBase64String(env.SaltBase64),
                    Convert.FromBase64String(env.NonceBase64),
                    Convert.FromBase64String(env.TagBase64),
                    Convert.FromBase64String(env.PayloadBase64),
                    passphrase);

                bool valid = string.Equals(DataProtectionHelper.ComputeSha256Hex(plainBytes), env.ChecksumSha256, StringComparison.OrdinalIgnoreCase);
                var decoded = JsonSerializer.Deserialize<ExportBundle>(plainBytes, JsonOptions)
                    ?? throw new InvalidDataException("Contenido de respaldo ilegible.");
                return (decoded, true, false, valid);
            }
            else
            {
                var plainBytes = Convert.FromBase64String(env.PayloadBase64);
                bool valid = string.Equals(DataProtectionHelper.ComputeSha256Hex(plainBytes), env.ChecksumSha256, StringComparison.OrdinalIgnoreCase);
                var decoded = JsonSerializer.Deserialize<ExportBundle>(plainBytes, JsonOptions)
                    ?? throw new InvalidDataException("Contenido de respaldo ilegible.");
                return (decoded, false, false, valid);
            }
        }

        var legacy = JsonSerializer.Deserialize<ExportBundle>(rawText, JsonOptions)
            ?? throw new InvalidDataException("El archivo no es una copia de seguridad válida de ChronoRule.");
        return (legacy, false, false, true);
    }

    private void EnforceBackupRetention()
    {
        try
        {
            int maxKeep = Math.Clamp(_settingsService.Current.MaxBackupRetentionCount, 1, 100);
            var files = Directory.EnumerateFiles(BackupsDirectory, "chronorule-backup-*.crbak")
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();

            foreach (var old in files.Skip(maxKeep))
            {
                old.Delete();
            }
        }
        catch
        {
        }
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
        }
        return sb.ToString();
    }
}
