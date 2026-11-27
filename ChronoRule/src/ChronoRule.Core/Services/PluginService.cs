using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;

namespace ChronoRule.Core.Services;

public sealed class PluginService : IPluginService
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private readonly INotificationService? _notificationService;
    private readonly IVariableService? _variableService;
    private readonly IAppLogger _logger;

    private readonly object _lock = new();
    private readonly List<PluginStateRecord> _plugins = new();
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string PluginsDirectory => Path.Combine(_settingsService.Current.StorageDirectory, "Plugins");

    public event EventHandler? PluginsChanged;

    public PluginService(
        SqliteConnectionFactory connectionFactory,
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        IAppLogger logger,
        INotificationService? notificationService = null,
        IVariableService? variableService = null)
    {
        _connectionFactory = connectionFactory;
        _settingsService = settingsService;
        _securityGuard = securityGuard;
        _logger = logger;
        _notificationService = notificationService;
        _variableService = variableService;
    }

    public async Task ReloadPluginsAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(PluginsDirectory);
        var approvals = await LoadApprovalsAsync(ct).ConfigureAwait(false);
        var loaded = new List<PluginStateRecord>();

        var files = Directory.GetFiles(PluginsDirectory, "*.crplugin.json", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var bytes = await File.ReadAllBytesAsync(file, ct).ConfigureAwait(false);
                var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                var json = Encoding.UTF8.GetString(bytes);
                var manifest = JsonSerializer.Deserialize<PluginManifest>(json, JsonOptions);
                if (manifest is null)
                {
                    continue;
                }

                var validation = _securityGuard.ValidatePluginManifest(manifest);
                var record = new PluginStateRecord
                {
                    Manifest = manifest,
                    FilePath = file,
                    ManifestSha256 = sha,
                    IsManifestValid = validation.IsValid,
                    ValidationMessage = validation.ErrorMessage ?? LocalizationManager.Get("Plug_ManifestValid")
                };

                if (approvals.TryGetValue(manifest.PluginId, out var stored))
                {
                    record.ApprovedAtUtc = stored.ApprovedAtUtc;
                    if (stored.Status == PluginApprovalStatus.Approved)
                    {
                        if (string.Equals(stored.ManifestSha256, sha, StringComparison.OrdinalIgnoreCase))
                        {
                            record.Status = PluginApprovalStatus.Approved;
                            record.ApprovedPermissions = stored.ApprovedPermissions;
                        }
                        else
                        {
                            // Auto-revoke when manifest content/hash changed on disk
                            record.Status = PluginApprovalStatus.RevokedByChange;
                            record.ValidationMessage = LocalizationManager.Get("Plug_Err_HashChanged");
                            await UpsertApprovalRowAsync(
                                manifest.PluginId,
                                manifest.Name,
                                manifest.Version,
                                stored.ManifestSha256,
                                PluginApprovalStatus.RevokedByChange,
                                Array.Empty<PluginPermission>(),
                                stored.ApprovedAtUtc,
                                ct).ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        record.Status = stored.Status;
                        record.ApprovedPermissions = stored.ApprovedPermissions;
                    }
                }
                else
                {
                    record.Status = PluginApprovalStatus.PendingApproval;
                }

                loaded.Add(record);
            }
            catch (Exception ex)
            {
                _logger.Warning(nameof(PluginService), $"No se pudo cargar complemento '{Path.GetFileName(file)}': {ex.Message}");
            }
        }

        lock (_lock)
        {
            _plugins.Clear();
            _plugins.AddRange(loaded);
        }

        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<PluginStateRecord> GetAllPlugins()
    {
        lock (_lock)
        {
            return _plugins.ToList();
        }
    }

    public IReadOnlyList<PluginStateRecord> GetApprovedPlugins()
    {
        lock (_lock)
        {
            return _plugins.Where(p => p.IsManifestValid && p.Status == PluginApprovalStatus.Approved).ToList();
        }
    }

    public async Task ApprovePluginAsync(string pluginId, CancellationToken ct = default)
    {
        PluginStateRecord? target;
        lock (_lock)
        {
            target = _plugins.FirstOrDefault(p => string.Equals(p.Manifest.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
        }

        if (target is null)
        {
            throw new InvalidOperationException("Complemento no encontrado.");
        }

        if (!target.IsManifestValid)
        {
            throw new InvalidOperationException(target.ValidationMessage);
        }

        var nowUtc = DateTime.UtcNow;
        var perms = target.Manifest.RequiredPermissions.ToList();

        await UpsertApprovalRowAsync(
            target.Manifest.PluginId,
            target.Manifest.Name,
            target.Manifest.Version,
            target.ManifestSha256,
            PluginApprovalStatus.Approved,
            perms,
            nowUtc,
            ct).ConfigureAwait(false);

        lock (_lock)
        {
            target.Status = PluginApprovalStatus.Approved;
            target.ApprovedPermissions = perms;
            target.ApprovedAtUtc = nowUtc;
        }

        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task RejectPluginAsync(string pluginId, bool revoke = false, CancellationToken ct = default)
    {
        PluginStateRecord? target;
        lock (_lock)
        {
            target = _plugins.FirstOrDefault(p => string.Equals(p.Manifest.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
        }

        if (target is null)
        {
            return;
        }

        var nextStatus = revoke ? PluginApprovalStatus.RevokedByChange : PluginApprovalStatus.Rejected;
        await UpsertApprovalRowAsync(
            target.Manifest.PluginId,
            target.Manifest.Name,
            target.Manifest.Version,
            target.ManifestSha256,
            nextStatus,
            Array.Empty<PluginPermission>(),
            target.ApprovedAtUtc,
            ct).ConfigureAwait(false);

        lock (_lock)
        {
            target.Status = nextStatus;
            target.ApprovedPermissions = new List<PluginPermission>();
        }

        PluginsChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool EvaluatePluginCondition(
        ConditionConfig condition,
        AutomationRule rule,
        IReadOnlyDictionary<string, string>? runtimeVariables,
        string? processName,
        string? windowTitle)
    {
        var approved = FindApprovedPluginWithHashCheck(condition.PluginId);
        if (approved is null)
        {
            return false;
        }

        var spec = approved.Manifest.Conditions
            .FirstOrDefault(c => string.Equals(c.ComponentId, condition.PluginComponentId, StringComparison.OrdinalIgnoreCase));
        if (spec is null)
        {
            return false;
        }

        var expectedTarget = ExpandPluginTemplate(spec.TemplateTarget, condition.PluginParameters);
        var kind = (spec.ExecutionKind ?? string.Empty).Trim().ToLowerInvariant();

        return kind switch
        {
            "matchprocess" => !string.IsNullOrWhiteSpace(processName) &&
                              string.Equals(SecurityGuard.NormalizeProcessName(processName), SecurityGuard.NormalizeProcessName(expectedTarget), StringComparison.OrdinalIgnoreCase),
            "matchtitle" => !string.IsNullOrWhiteSpace(windowTitle) &&
                            !string.IsNullOrWhiteSpace(expectedTarget) &&
                            windowTitle.Contains(expectedTarget, StringComparison.OrdinalIgnoreCase),
            "matchvariable" => runtimeVariables is not null &&
                               runtimeVariables.TryGetValue(expectedTarget, out var actual) &&
                               string.Equals(actual, ExpandPluginTemplate(spec.TemplateArguments, condition.PluginParameters), StringComparison.OrdinalIgnoreCase),
            _ => false
        };
    }

    public async Task<PluginExecutionResult> ExecutePluginActionAsync(
        ActionConfig action,
        AutomationRule rule,
        IReadOnlyDictionary<string, string> expandedTokens,
        CancellationToken ct = default)
    {
        var approved = FindApprovedPluginWithHashCheck(action.PluginId);
        if (approved is null)
        {
            return new PluginExecutionResult
            {
                Executed = false,
                Status = ExecutionStatus.Blocked,
                Message = LocalizationManager.Get("Plug_Err_NotApprovedOrChanged")
            };
        }

        var spec = approved.Manifest.Actions
            .FirstOrDefault(a => string.Equals(a.ComponentId, action.PluginComponentId, StringComparison.OrdinalIgnoreCase));
        if (spec is null)
        {
            return new PluginExecutionResult
            {
                Executed = false,
                Status = ExecutionStatus.Failed,
                Message = LocalizationManager.Get("Plug_Err_ComponentNotFound")
            };
        }

        var target = ExpandTokens(spec.TemplateTarget, expandedTokens);
        var args = ExpandTokens(spec.TemplateArguments, expandedTokens);
        var kind = (spec.ExecutionKind ?? string.Empty).Trim().ToLowerInvariant();

        switch (kind)
        {
            case "notification":
                _notificationService?.ShowNotification(
                    string.IsNullOrWhiteSpace(target) ? approved.Manifest.Name : target,
                    string.IsNullOrWhiteSpace(args) ? spec.DisplayName : args);
                return new PluginExecutionResult
                {
                    Executed = true,
                    Status = ExecutionStatus.Success,
                    Message = $"[{approved.Manifest.Name}] Notificación emitida.",
                    Outputs = { ["plugin"] = approved.Manifest.PluginId, ["title"] = target }
                };

            case "openurl":
                if (!HasApprovedPermission(approved, PluginPermission.NetworkHttp))
                {
                    return DeniedPerm(PluginPermission.NetworkHttp);
                }
                var urlCheck = _securityGuard.ValidateUrl(target);
                if (!urlCheck.IsValid)
                {
                    return new PluginExecutionResult { Executed = false, Status = ExecutionStatus.Blocked, Message = urlCheck.ErrorMessage ?? "URL bloqueada" };
                }
                using (Process.Start(new ProcessStartInfo { FileName = target, UseShellExecute = true })) { }
                return new PluginExecutionResult
                {
                    Executed = true,
                    Status = ExecutionStatus.Success,
                    Message = $"[{approved.Manifest.Name}] URL abierta: {target}",
                    Outputs = { ["url"] = target }
                };

            case "webhook":
                if (!HasApprovedPermission(approved, PluginPermission.NetworkHttp))
                {
                    return DeniedPerm(PluginPermission.NetworkHttp);
                }
                var hookCheck = _securityGuard.ValidateUrl(target);
                if (!hookCheck.IsValid)
                {
                    return new PluginExecutionResult { Executed = false, Status = ExecutionStatus.Blocked, Message = hookCheck.ErrorMessage ?? "Webhook bloqueado" };
                }
                using (var req = new HttpRequestMessage(HttpMethod.Post, target)
                {
                    Content = new StringContent(args, Encoding.UTF8, "application/json")
                })
                using (var resp = await SharedHttpClient.SendAsync(req, ct).ConfigureAwait(false))
                {
                    return new PluginExecutionResult
                    {
                        Executed = resp.IsSuccessStatusCode,
                        Status = resp.IsSuccessStatusCode ? ExecutionStatus.Success : ExecutionStatus.Failed,
                        Message = $"[{approved.Manifest.Name}] Webhook HTTP {(int)resp.StatusCode}",
                        Outputs = { ["http_status"] = ((int)resp.StatusCode).ToString() }
                    };
                }

            case "writenote":
                if (!HasApprovedPermission(approved, PluginPermission.ModifyFiles))
                {
                    return DeniedPerm(PluginPermission.ModifyFiles);
                }
                var notesDir = Path.Combine(_settingsService.Current.StorageDirectory, "Notes");
                Directory.CreateDirectory(notesDir);
                var safeName = string.IsNullOrWhiteSpace(target) ? $"{approved.Manifest.PluginId}.txt" : Path.GetFileName(target);
                var notePath = Path.Combine(notesDir, safeName);
                await File.AppendAllTextAsync(notePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {args}{Environment.NewLine}", ct).ConfigureAwait(false);
                return new PluginExecutionResult
                {
                    Executed = true,
                    Status = ExecutionStatus.Success,
                    Message = $"[{approved.Manifest.Name}] Nota escrita en {safeName}",
                    Outputs = { ["file_path"] = notePath }
                };

            case "setvariable":
                if (!HasApprovedPermission(approved, PluginPermission.ReadVariables) || _variableService is null)
                {
                    return DeniedPerm(PluginPermission.ReadVariables);
                }
                if (string.IsNullOrWhiteSpace(target))
                {
                    return new PluginExecutionResult { Executed = false, Status = ExecutionStatus.Failed, Message = "Clave de variable vacía." };
                }
                await _variableService.SetAsync(VariableScope.Global, target, VariableDataType.Text, args, rule.Id, ct).ConfigureAwait(false);
                return new PluginExecutionResult
                {
                    Executed = true,
                    Status = ExecutionStatus.Success,
                    Message = $"[{approved.Manifest.Name}] global.{target} = {args}",
                    Outputs = { ["variable_key"] = target, ["value"] = args }
                };

            case "process":
                if (!HasApprovedPermission(approved, PluginPermission.RunExternalProcess))
                {
                    return DeniedPerm(PluginPermission.RunExternalProcess);
                }
                if (!_settingsService.Current.AllowCustomCommands)
                {
                    return new PluginExecutionResult { Executed = false, Status = ExecutionStatus.Blocked, Message = LocalizationManager.Get("Sec_CmdDisabled") };
                }
                var cmdCheck = _securityGuard.ValidateExecutablePath(target);
                if (!cmdCheck.IsValid)
                {
                    return new PluginExecutionResult { Executed = false, Status = ExecutionStatus.Blocked, Message = cmdCheck.ErrorMessage ?? "Ejecutable bloqueado." };
                }
                using (Process.Start(new ProcessStartInfo { FileName = target, Arguments = args, UseShellExecute = true })) { }
                return new PluginExecutionResult
                {
                    Executed = true,
                    Status = ExecutionStatus.Success,
                    Message = $"[{approved.Manifest.Name}] Proceso iniciado: {target}",
                    Outputs = { ["executable"] = target }
                };

            default:
                return new PluginExecutionResult
                {
                    Executed = false,
                    Status = ExecutionStatus.Failed,
                    Message = LocalizationManager.Format("Plug_Err_UnsupportedKind", spec.ExecutionKind)
                };
        }
    }

    public async Task<string> CreateSamplePluginManifestAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(PluginsDirectory);
        var samplePath = Path.Combine(PluginsDirectory, "focus-logger.crplugin.json");
        var sample = new PluginManifest
        {
            PluginId = "chronorule.sample.focuslogger",
            Name = "Bitácora Rápida de Enfoque",
            Version = "1.0.0",
            Author = "ChronoRule",
            Description = "Ejemplo declarativo seguro de complemento para registrar marcas de enfoque en Notes.",
            RequiredPermissions = { PluginPermission.ModifyFiles },
            Triggers =
            {
                new PluginComponentSpec
                {
                    ComponentId = "manual_mark",
                    Kind = "Trigger",
                    DisplayName = "Marca externa (API/CLI)",
                    Description = "Se dispara mediante CLI o API local."
                }
            },
            Actions =
            {
                new PluginComponentSpec
                {
                    ComponentId = "append_focus_mark",
                    Kind = "Action",
                    DisplayName = "Registrar marca de enfoque",
                    Description = "Agrega una línea con la app activa y el perfil actual.",
                    ExecutionKind = "WriteNote",
                    TemplateTarget = "plugin-enfoque.txt",
                    TemplateArguments = "Perfil={profile} | App={app} | {param.nota}",
                    ParameterKeys = { "nota" }
                }
            }
        };

        await File.WriteAllTextAsync(samplePath, JsonSerializer.Serialize(sample, JsonOptions), Encoding.UTF8, ct).ConfigureAwait(false);
        await ReloadPluginsAsync(ct).ConfigureAwait(false);
        return samplePath;
    }

    private PluginStateRecord? FindApprovedPluginWithHashCheck(string pluginId)
    {
        PluginStateRecord? rec;
        lock (_lock)
        {
            rec = _plugins.FirstOrDefault(p => string.Equals(p.Manifest.PluginId, pluginId, StringComparison.OrdinalIgnoreCase));
        }

        if (rec is null || !rec.IsManifestValid || rec.Status != PluginApprovalStatus.Approved)
        {
            return null;
        }

        // Re-verify hash on disk prior to execution
        if (!File.Exists(rec.FilePath))
        {
            rec.Status = PluginApprovalStatus.RevokedByChange;
            return null;
        }

        var currentBytes = File.ReadAllBytes(rec.FilePath);
        var currentSha = Convert.ToHexString(SHA256.HashData(currentBytes)).ToLowerInvariant();
        if (!string.Equals(currentSha, rec.ManifestSha256, StringComparison.OrdinalIgnoreCase))
        {
            rec.Status = PluginApprovalStatus.RevokedByChange;
            rec.ValidationMessage = LocalizationManager.Get("Plug_Err_HashChanged");
            return null;
        }

        return rec;
    }

    private static bool HasApprovedPermission(PluginStateRecord record, PluginPermission perm)
    {
        return record.ApprovedPermissions.Contains(perm) && record.Manifest.RequiredPermissions.Contains(perm);
    }

    private static PluginExecutionResult DeniedPerm(PluginPermission perm)
    {
        return new PluginExecutionResult
        {
            Executed = false,
            Status = ExecutionStatus.Blocked,
            Message = LocalizationManager.Format("Plug_Err_MissingPerm", "Runtime", perm.ToString())
        };
    }

    private static string ExpandPluginTemplate(string? template, IReadOnlyDictionary<string, string> pluginParams)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        var s = template;
        foreach (var kv in pluginParams)
        {
            s = s.Replace($"{{param.{kv.Key}}}", kv.Value, StringComparison.OrdinalIgnoreCase);
        }
        return s;
    }

    private static string ExpandTokens(string? template, IReadOnlyDictionary<string, string> tokens)
    {
        if (string.IsNullOrEmpty(template)) return string.Empty;
        var s = template;
        foreach (var kv in tokens)
        {
            s = s.Replace($"{{{kv.Key}}}", kv.Value, StringComparison.OrdinalIgnoreCase);
        }
        return s;
    }

    private async Task<Dictionary<string, (string ManifestSha256, PluginApprovalStatus Status, List<PluginPermission> ApprovedPermissions, DateTime? ApprovedAtUtc)>> LoadApprovalsAsync(CancellationToken ct)
    {
        var map = new Dictionary<string, (string, PluginApprovalStatus, List<PluginPermission>, DateTime?)>(StringComparer.OrdinalIgnoreCase);
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT PluginId, ManifestSha256, Status, ApprovedPermissionsJson, ApprovedAtUtc FROM PluginApprovals;";

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var id = reader.GetString(0);
            var sha = reader.GetString(1);
            var status = (PluginApprovalStatus)reader.GetInt32(2);
            var permsJson = reader.GetString(3);
            var perms = JsonSerializer.Deserialize<List<PluginPermission>>(permsJson, JsonOptions) ?? new List<PluginPermission>();
            DateTime? approvedAt = reader.IsDBNull(4) ? null : DateTime.Parse(reader.GetString(4), null, System.Globalization.DateTimeStyles.RoundtripKind);
            map[id] = (sha, status, perms, approvedAt);
        }

        return map;
    }

    private async Task UpsertApprovalRowAsync(
        string pluginId,
        string name,
        string version,
        string sha256,
        PluginApprovalStatus status,
        IReadOnlyList<PluginPermission> permissions,
        DateTime? approvedAtUtc,
        CancellationToken ct)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(ct).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO PluginApprovals (PluginId, Name, Version, ManifestSha256, Status, ApprovedPermissionsJson, ApprovedAtUtc, UpdatedAtUtc)
            VALUES ($id, $name, $ver, $sha, $status, $perms, $appAt, $updAt)
            ON CONFLICT(PluginId) DO UPDATE SET
                Name = excluded.Name,
                Version = excluded.Version,
                ManifestSha256 = excluded.ManifestSha256,
                Status = excluded.Status,
                ApprovedPermissionsJson = excluded.ApprovedPermissionsJson,
                ApprovedAtUtc = excluded.ApprovedAtUtc,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """;
        cmd.Parameters.AddWithValue("$id", pluginId);
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$ver", version);
        cmd.Parameters.AddWithValue("$sha", sha256);
        cmd.Parameters.AddWithValue("$status", (int)status);
        cmd.Parameters.AddWithValue("$perms", JsonSerializer.Serialize(permissions, JsonOptions));
        cmd.Parameters.AddWithValue("$appAt", approvedAtUtc.HasValue ? approvedAtUtc.Value.ToString("O") : DBNull.Value);
        cmd.Parameters.AddWithValue("$updAt", DateTime.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
