using System.IO;
using System.Text;
using System.Text.Json;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class DataPortabilityService : IDataPortabilityService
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

    public DataPortabilityService(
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

    public async Task ExportConfigurationAsync(string filePath, bool includeSettings = true, CancellationToken ct = default)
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
            Settings = includeSettings ? _settingsService.Current : null,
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

        var json = JsonSerializer.Serialize(bundle, JsonOptions);
        await File.WriteAllTextAsync(filePath, json, Encoding.UTF8, ct).ConfigureAwait(false);
        _logger.Info(nameof(DataPortabilityService), $"Configuración exportada correctamente a {filePath}.");
    }

    public async Task<(int ImportedCategories, int ImportedMappings, int ImportedRules)> ImportConfigurationAsync(
        string filePath,
        bool overwriteExistingRules = false,
        CancellationToken ct = default)
    {
        var json = await File.ReadAllTextAsync(filePath, ct).ConfigureAwait(false);
        var bundle = JsonSerializer.Deserialize<ExportBundle>(json, JsonOptions)
            ?? throw new InvalidDataException("El archivo JSON no contiene un paquete de exportación válido.");

        int importedCats = 0;
        int importedMappings = 0;
        int importedRules = 0;

        foreach (var cat in bundle.Categories)
        {
            if (string.IsNullOrWhiteSpace(cat.Name))
            {
                continue;
            }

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
                importedCats++;
            }
        }

        var allCategories = await _categoryRepository.GetAllAsync(ct).ConfigureAwait(false);
        var defaultCat = allCategories.FirstOrDefault(c => c.IsDefault) ?? allCategories.First();

        foreach (var map in bundle.AppMappings)
        {
            if (string.IsNullOrWhiteSpace(map.ProcessName))
            {
                continue;
            }

            var targetCat = allCategories.FirstOrDefault(c => string.Equals(c.Name, map.CategoryName, StringComparison.OrdinalIgnoreCase))
                            ?? defaultCat;

            var app = await _activityRepository.UpsertApplicationAsync(
                map.ProcessName,
                map.DisplayName,
                string.Empty,
                targetCat.Id,
                ct).ConfigureAwait(false);

            await _activityRepository.UpdateApplicationCategoryAsync(app.Id, targetCat.Id, ct).ConfigureAwait(false);
            await _activityRepository.SetApplicationExcludedAsync(app.Id, map.IsExcluded, ct).ConfigureAwait(false);
            importedMappings++;
        }

        foreach (var rule in bundle.Rules)
        {
            var validation = _securityGuard.ValidateRule(rule);
            if (!validation.IsValid)
            {
                _logger.Warning(nameof(DataPortabilityService), $"Regla omitida en importación ('{rule.Name}'): {validation.ErrorMessage}");
                continue;
            }

            var existingRule = await _ruleRepository.GetByIdAsync(rule.Id, ct).ConfigureAwait(false);
            if (existingRule is not null && !overwriteExistingRules)
            {
                rule.Id = Guid.NewGuid();
            }

            await _ruleRepository.SaveAsync(rule, ct).ConfigureAwait(false);
            importedRules++;
        }

        if (_variableRepository is not null && bundle.Variables.Count > 0)
        {
            foreach (var v in bundle.Variables)
            {
                if (string.IsNullOrWhiteSpace(v.Key)) continue;
                await _variableRepository.UpsertAsync(v, ct).ConfigureAwait(false);
            }
        }

        if (bundle.Settings is not null)
        {
            // Keep local StorageDirectory and never auto-enable CustomCommands silently on import
            bundle.Settings.StorageDirectory = _settingsService.Current.StorageDirectory;
            bundle.Settings.AllowCustomCommands = _settingsService.Current.AllowCustomCommands;
            await _settingsService.SaveAsync(bundle.Settings, ct).ConfigureAwait(false);
        }

        _logger.Info(nameof(DataPortabilityService),
            $"Importación completada: {importedCats} categorías, {importedMappings} mapeos de apps, {importedRules} reglas.");

        return (importedCats, importedMappings, importedRules);
    }

    public async Task ExportActivityCsvAsync(string filePath, DateTime startLocal, DateTime endLocal, CancellationToken ct = default)
    {
        var sessions = await _activityRepository.QuerySessionsAsync(startLocal, endLocal, includeIdle: true, limit: 100000, ct: ct)
            .ConfigureAwait(false);

        var sb = new StringBuilder();
        sb.AppendLine("Id,Proceso,Aplicacion,Categoria,InicioLocal,FinLocal,DuracionSegundos,Estado,EsInactivo,IdentificadorPestana,TituloVentana");

        foreach (var s in sessions)
        {
            sb.Append(s.Id).Append(',')
              .Append(EscapeCsv(s.ProcessName)).Append(',')
              .Append(EscapeCsv(s.ApplicationName)).Append(',')
              .Append(EscapeCsv(s.CategoryName)).Append(',')
              .Append(s.StartTimeLocal.ToString("yyyy-MM-dd HH:mm:ss")).Append(',')
              .Append(s.EndTimeLocal.ToString("yyyy-MM-dd HH:mm:ss")).Append(',')
              .Append(s.DurationSeconds).Append(',')
              .Append(s.State).Append(',')
              .Append(s.IsIdle ? "Si" : "No").Append(',')
              .Append(EscapeCsv(s.ResolvedTabIdentifier)).Append(',')
              .AppendLine(EscapeCsv(s.WindowTitle ?? string.Empty));
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct)
            .ConfigureAwait(false);
    }

    private static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "\"\"";
        }

        // Prevent spreadsheet formula injection
        var safe = value.StartsWith('=') || value.StartsWith('+') || value.StartsWith('-') || value.StartsWith('@')
            ? "'" + value
            : value;

        return "\"" + safe.Replace("\"", "\"\"") + "\"";
    }
}
