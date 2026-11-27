using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Mail;
using System.Text;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.Core.Automation;

internal sealed class MoveFileActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.MoveFile;

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var rawSrc = Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.SourceFilePath, context, ownerRule.Name).Trim().Trim('"'));
        var rawDst = Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.DestinationPath, context, ownerRule.Name).Trim().Trim('"'));

        if (!SecurityGuard.ValidateSafeFileOrFolderPath(rawSrc) || !SecurityGuard.ValidateSafeFileOrFolderPath(rawDst))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Ruta de archivo bloqueada por seguridad."));
        }

        if (!File.Exists(rawSrc))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, $"Archivo origen no encontrado: {rawSrc}"));
        }

        var targetPath = Directory.Exists(rawDst) || rawDst.EndsWith(Path.DirectorySeparatorChar)
            ? Path.Combine(rawDst, Path.GetFileName(rawSrc))
            : rawDst;

        if (!SecurityGuard.ValidateSafeFileOrFolderPath(targetPath))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Ruta destino bloqueada por seguridad."));
        }

        var destDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(destDir)) Directory.CreateDirectory(destDir);
        targetPath = FileHandlerHelpers.EnsureUniquePath(targetPath);

        File.Move(rawSrc, targetPath, overwrite: false);

        var undo = new UndoableActionRecord
        {
            RuleId = ownerRule.Id,
            RuleName = ownerRule.Name,
            ActionType = ActionType.MoveFile,
            CommandType = UndoCommandType.MoveFileBack,
            Description = $"Devolver archivo: {Path.GetFileName(targetPath)}",
            Payload = new Dictionary<string, string>
            {
                ["currentPath"] = targetPath,
                ["originalPath"] = rawSrc
            }
        };

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Archivo movido a: {targetPath}",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["source_path"] = rawSrc,
                ["destination_path"] = targetPath
            },
            UndoRecord: undo));
    }
}

internal sealed class CopyFileActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.CopyFile;

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var rawSrc = Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.SourceFilePath, context, ownerRule.Name).Trim().Trim('"'));
        var rawDst = Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.DestinationPath, context, ownerRule.Name).Trim().Trim('"'));

        if (!SecurityGuard.ValidateSafeFileOrFolderPath(rawSrc) || !SecurityGuard.ValidateSafeFileOrFolderPath(rawDst))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Ruta de archivo bloqueada por seguridad."));
        }

        if (!File.Exists(rawSrc))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, $"Archivo origen no encontrado: {rawSrc}"));
        }

        var targetPath = Directory.Exists(rawDst) || rawDst.EndsWith(Path.DirectorySeparatorChar)
            ? Path.Combine(rawDst, Path.GetFileName(rawSrc))
            : rawDst;

        if (!SecurityGuard.ValidateSafeFileOrFolderPath(targetPath))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Ruta destino bloqueada por seguridad."));
        }

        var destDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(destDir)) Directory.CreateDirectory(destDir);
        targetPath = FileHandlerHelpers.EnsureUniquePath(targetPath);

        File.Copy(rawSrc, targetPath, overwrite: false);
        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Archivo copiado a: {targetPath}",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["source_path"] = rawSrc,
                ["destination_path"] = targetPath
            }));
    }
}

internal sealed class RenameFileActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.RenameFile;

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var rawSrc = Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.SourceFilePath, context, ownerRule.Name).Trim().Trim('"'));
        var expandedName = PlaceholderExpander.Expand(action.RenamePattern, context, ownerRule.Name).Trim();
        var cleanName = Path.GetFileName(expandedName);

        if (!SecurityGuard.ValidateSafeFileOrFolderPath(rawSrc) || string.IsNullOrWhiteSpace(cleanName))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Nombre o ruta inválida para renombrar."));
        }

        if (!File.Exists(rawSrc))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, $"Archivo no encontrado: {rawSrc}"));
        }

        var origExt = Path.GetExtension(rawSrc);
        if (string.IsNullOrWhiteSpace(Path.GetExtension(cleanName)) && !string.IsNullOrWhiteSpace(origExt))
        {
            cleanName += origExt;
        }

        var parentDir = Path.GetDirectoryName(rawSrc) ?? string.Empty;
        var targetPath = FileHandlerHelpers.EnsureUniquePath(Path.Combine(parentDir, cleanName));
        if (!SecurityGuard.ValidateSafeFileOrFolderPath(targetPath))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Ruta destino bloqueada por seguridad."));
        }

        File.Move(rawSrc, targetPath, overwrite: false);

        var undo = new UndoableActionRecord
        {
            RuleId = ownerRule.Id,
            RuleName = ownerRule.Name,
            ActionType = ActionType.RenameFile,
            CommandType = UndoCommandType.MoveFileBack,
            Description = $"Restaurar nombre: {Path.GetFileName(rawSrc)}",
            Payload = new Dictionary<string, string>
            {
                ["currentPath"] = targetPath,
                ["originalPath"] = rawSrc
            }
        };

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Archivo renombrado a: {Path.GetFileName(targetPath)}",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["original_path"] = rawSrc,
                ["renamed_path"] = targetPath
            },
            UndoRecord: undo));
    }
}

internal sealed class OrganizeFolderByRulesActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.OrganizeFolderByRules;

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var rawFolder = Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.FolderPath, context, ownerRule.Name).Trim().Trim('"'));
        if (!SecurityGuard.ValidateSafeFileOrFolderPath(rawFolder))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Carpeta protegida o inválida."));
        }

        if (!Directory.Exists(rawFolder))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, $"La carpeta no existe: {rawFolder}"));
        }

        var movedPairs = new List<string>();
        int processed = 0;

        foreach (var file in Directory.EnumerateFiles(rawFolder, "*", SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();
            if (++processed > 500) break;

            try
            {
                var info = new FileInfo(file);
                if ((info.Attributes & FileAttributes.Hidden) != 0 || (info.Attributes & FileAttributes.System) != 0)
                {
                    continue;
                }

                var categoryFolder = FileHandlerHelpers.ResolveFileCategoryFolder(info.Extension);
                var monthFolder = info.LastWriteTime.ToString("yyyy-MM");
                var destDir = Path.Combine(rawFolder, categoryFolder, monthFolder);
                Directory.CreateDirectory(destDir);

                var destFile = FileHandlerHelpers.EnsureUniquePath(Path.Combine(destDir, info.Name));
                File.Move(file, destFile, overwrite: false);
                movedPairs.Add($"{destFile}|{file}");
            }
            catch
            {
            }
        }

        UndoableActionRecord? undo = movedPairs.Count > 0
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.OrganizeFolderByRules,
                CommandType = UndoCommandType.MoveFileBack,
                Description = $"Revertir organización ({movedPairs.Count} archivos)",
                Payload = new Dictionary<string, string>
                {
                    ["pairs"] = string.Join("\n", movedPairs)
                }
            }
            : null;

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Carpeta ordenada: {movedPairs.Count} archivo(s) archivados por tipo y mes.",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["folder_path"] = rawFolder,
                ["moved_count"] = movedPairs.Count.ToString()
            },
            UndoRecord: undo));
    }
}

internal sealed class CreateDailyFolderActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.CreateDailyFolder;

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var baseFolder = Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.FolderPath, context, ownerRule.Name).Trim().Trim('"'));
        if (!SecurityGuard.ValidateSafeFileOrFolderPath(baseFolder))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Carpeta base inválida o protegida."));
        }

        var dailyPath = Path.Combine(baseFolder, context.NowLocal.ToString("yyyy-MM-dd"));
        Directory.CreateDirectory(dailyPath);

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Carpeta del día lista: {dailyPath}",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["created_folder"] = dailyPath
            }));
    }
}

internal sealed class CleanTempFilesActionHandler : IActionHandler
{
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;

    public ActionType SupportedType => ActionType.CleanTempFiles;

    public CleanTempFilesActionHandler(ISettingsService settingsService, IConfirmationService confirmationService)
    {
        _settingsService = settingsService;
        _confirmationService = confirmationService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var targetDir = string.IsNullOrWhiteSpace(action.FolderPath)
            ? Path.GetTempPath()
            : Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.FolderPath, context, ownerRule.Name).Trim().Trim('"'));

        if (!SecurityGuard.ValidateSafeFileOrFolderPath(targetDir))
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Carpeta bloqueada por seguridad.");
        }

        if (!Directory.Exists(targetDir))
        {
            return new ActionExecutionOutcome(ExecutionStatus.Warning, $"Carpeta temporal no encontrada: {targetDir}");
        }

        int maxAgeHours = Math.Clamp(action.CleanMaxAgeHours, 1, 8760);
        if (action.RequireConfirmation || _settingsService.Current.ConfirmDestructiveActions)
        {
            bool confirmed = await _confirmationService.ConfirmAsync(
                "Confirmar limpieza de temporales",
                $"La regla '{ownerRule.Name}' eliminará archivos de más de {maxAgeHours}h en:\n{targetDir}\n\n¿Deseás continuar?",
                ConfirmationRiskLevel.Destructive).ConfigureAwait(false);
            if (!confirmed)
            {
                return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Limpieza cancelada por el usuario.");
            }
        }

        var cutoff = DateTime.UtcNow.AddHours(-maxAgeHours);
        int deleted = 0;
        long reclaimedBytes = 0;

        foreach (var file in Directory.EnumerateFiles(targetDir, "*", SearchOption.TopDirectoryOnly))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var fi = new FileInfo(file);
                if (fi.LastWriteTimeUtc < cutoff)
                {
                    long len = fi.Length;
                    fi.Delete();
                    deleted++;
                    reclaimedBytes += len;
                }
            }
            catch
            {
            }
        }

        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Limpieza completa: {deleted} archivo(s) eliminados ({reclaimedBytes / 1024} KB liberados).",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["deleted_count"] = deleted.ToString(),
                ["reclaimed_kb"] = (reclaimedBytes / 1024).ToString()
            });
    }
}

internal sealed class SendWebhookActionHandler : IActionHandler
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly SecurityGuard _securityGuard;
    private readonly ISettingsService _settingsService;

    public ActionType SupportedType => ActionType.SendWebhook;

    public SendWebhookActionHandler(SecurityGuard securityGuard, ISettingsService settingsService)
    {
        _securityGuard = securityGuard;
        _settingsService = settingsService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var rawUrl = string.IsNullOrWhiteSpace(action.WebhookUrl)
            ? _settingsService.Current.DefaultWebhookUrl
            : action.WebhookUrl;
        var url = PlaceholderExpander.Expand(rawUrl, context, ownerRule.Name).Trim();
        var check = _securityGuard.ValidateUrl(url);
        if (!check.IsValid)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "URL de webhook bloqueada.", check.ErrorMessage);
        }

        var bodyTemplate = string.IsNullOrWhiteSpace(action.WebhookPayloadTemplate)
            ? "{\"rule\":\"{rule}\",\"app\":\"{app}\",\"profile\":\"{profile}\",\"activeMin\":{active_min}}"
            : action.WebhookPayloadTemplate;
        var payload = PlaceholderExpander.Expand(bodyTemplate, context, ownerRule.Name);

        using var content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var resp = await SharedHttp.PostAsync(url, content, ct).ConfigureAwait(false);
        string respText = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (respText.Length > 300) respText = respText[..300];

        var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["status_code"] = ((int)resp.StatusCode).ToString(),
            ["response"] = respText
        };

        return resp.IsSuccessStatusCode
            ? new ActionExecutionOutcome(ExecutionStatus.Success, $"Webhook enviado (HTTP {(int)resp.StatusCode}).", OutputData: outputs)
            : new ActionExecutionOutcome(ExecutionStatus.Failed, $"Webhook falló con HTTP {(int)resp.StatusCode}.", respText, outputs);
    }
}

internal sealed class SendEmailSummaryActionHandler : IActionHandler
{
    private readonly ISettingsService _settingsService;

    public ActionType SupportedType => ActionType.SendEmailSummary;

    public SendEmailSummaryActionHandler(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var to = PlaceholderExpander.Expand(action.EmailRecipient, context, ownerRule.Name).Trim();
        if (string.IsNullOrWhiteSpace(to) || !to.Contains('@'))
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Destinatario de correo inválido.");
        }

        var subject = PlaceholderExpander.Expand(action.EmailSubject, context, ownerRule.Name);
        var body = PlaceholderExpander.Expand(action.EmailBodyTemplate, context, ownerRule.Name);
        var settings = _settingsService.Current;

        if (string.IsNullOrWhiteSpace(settings.SmtpHost))
        {
            var outboxDir = Path.Combine(settings.StorageDirectory, "Outbox");
            Directory.CreateDirectory(outboxDir);
            var draftPath = Path.Combine(outboxDir, $"resumen-{context.NowLocal:yyyyMMdd-HHmmss}.eml");
            var eml = $"To: {to}\r\nSubject: {subject}\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n{body}\r\n";
            await File.WriteAllTextAsync(draftPath, eml, ct).ConfigureAwait(false);

            return new ActionExecutionOutcome(
                ExecutionStatus.Warning,
                $"SMTP sin configurar en Ajustes; borrador guardado en {Path.GetFileName(draftPath)}.",
                OutputData: new(StringComparer.OrdinalIgnoreCase) { ["draft_path"] = draftPath });
        }

        var fromAddress = string.IsNullOrWhiteSpace(settings.SmtpFromEmail)
            ? (string.IsNullOrWhiteSpace(settings.SmtpUsername) ? "chronorule@localhost" : settings.SmtpUsername)
            : settings.SmtpFromEmail;

        using var message = new MailMessage(fromAddress, to, subject, body);
        using var client = new SmtpClient(settings.SmtpHost.Trim(), Math.Clamp(settings.SmtpPort, 1, 65535))
        {
            EnableSsl = settings.SmtpUseSsl,
            Timeout = 15000
        };

        var envPass = Environment.GetEnvironmentVariable("CHRONORULE_SMTP_PASSWORD");
        if (!string.IsNullOrWhiteSpace(settings.SmtpUsername) && !string.IsNullOrWhiteSpace(envPass))
        {
            client.Credentials = new NetworkCredential(settings.SmtpUsername.Trim(), envPass);
        }

        await client.SendMailAsync(message, ct).ConfigureAwait(false);
        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Resumen enviado por correo a {to}.",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["recipient"] = to,
                ["subject"] = subject
            });
    }
}

internal sealed class WriteCalendarEventActionHandler : IActionHandler
{
    private readonly ISettingsService _settingsService;

    public ActionType SupportedType => ActionType.WriteCalendarEvent;

    public WriteCalendarEventActionHandler(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var calDir = string.IsNullOrWhiteSpace(_settingsService.Current.CalendarOutputFolder)
            ? Path.Combine(_settingsService.Current.StorageDirectory, "Calendar")
            : _settingsService.Current.CalendarOutputFolder;
        Directory.CreateDirectory(calDir);

        var title = PlaceholderExpander.Expand(action.CalendarEventTitle, context, ownerRule.Name).Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            title = $"ChronoRule · {ownerRule.Name}";
        }

        int durationMins = Math.Clamp(action.CalendarDurationMinutes, 5, 1440);
        var startUtc = context.NowUtc;
        var endUtc = startUtc.AddMinutes(durationMins);
        var uid = $"{Guid.NewGuid():N}@chronorule.local";

        var desc = PlaceholderExpander.Expand(
            string.IsNullOrWhiteSpace(action.NoteContent)
                ? "Generado por regla '{rule}' | Perfil: {profile} | Tiempo activo: {active_min} min"
                : action.NoteContent,
            context,
            ownerRule.Name);

        var ics = new StringBuilder()
            .AppendLine("BEGIN:VCALENDAR")
            .AppendLine("VERSION:2.0")
            .AppendLine("PRODID:-//ChronoRule//Automation//ES")
            .AppendLine("BEGIN:VEVENT")
            .AppendLine($"UID:{uid}")
            .AppendLine($"DTSTAMP:{startUtc:yyyyMMdd'T'HHmmss'Z'}")
            .AppendLine($"DTSTART:{startUtc:yyyyMMdd'T'HHmmss'Z'}")
            .AppendLine($"DTEND:{endUtc:yyyyMMdd'T'HHmmss'Z'}")
            .AppendLine($"SUMMARY:{FileHandlerHelpers.EscapeIcsText(title)}")
            .AppendLine($"DESCRIPTION:{FileHandlerHelpers.EscapeIcsText(desc)}")
            .AppendLine("END:VEVENT")
            .AppendLine("END:VCALENDAR")
            .ToString();

        var fileName = $"evento-{context.NowLocal:yyyyMMdd-HHmmss}.ics";
        var fullPath = Path.Combine(calDir, fileName);
        await File.WriteAllTextAsync(fullPath, ics, Encoding.UTF8, ct).ConfigureAwait(false);

        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Evento .ics creado: {fileName}",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["ics_path"] = fullPath,
                ["event_title"] = title
            });
    }
}

internal sealed class CaptureWindowScreenshotActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly IWindowDetector? _windowDetector;
    private readonly ISettingsService _settingsService;

    public ActionType SupportedType => ActionType.CaptureWindowScreenshot;

    public CaptureWindowScreenshotActionHandler(
        ISystemControlService? systemControlService,
        IWindowDetector? windowDetector,
        ISettingsService settingsService)
    {
        _systemControlService = systemControlService;
        _windowDetector = windowDetector;
        _settingsService = settingsService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Servicio de captura no disponible."));
        }

        var (hwnd, _, _, _, _) = WindowMatchResolver.Resolve(action, context, _windowDetector, fallbackToForegroundWhenEmpty: true);
        var destDir = !string.IsNullOrWhiteSpace(action.FolderPath) && SecurityGuard.ValidateSafeFileOrFolderPath(action.FolderPath)
            ? Environment.ExpandEnvironmentVariables(PlaceholderExpander.Expand(action.FolderPath, context, ownerRule.Name).Trim())
            : Path.Combine(_settingsService.Current.StorageDirectory, "Captures");

        var (ok, filePath, msg) = _systemControlService.CaptureWindowScreenshot(hwnd != nint.Zero ? hwnd : null, destDir);
        return Task.FromResult(ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, msg, OutputData: new(StringComparer.OrdinalIgnoreCase) { ["screenshot_path"] = filePath ?? string.Empty })
            : new ActionExecutionOutcome(ExecutionStatus.Warning, msg));
    }
}

internal sealed class WriteDailyJournalTemplateActionHandler : IActionHandler
{
    private readonly ISettingsService _settingsService;

    public ActionType SupportedType => ActionType.WriteDailyJournalTemplate;

    public WriteDailyJournalTemplateActionHandler(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var journalDir = Path.Combine(_settingsService.Current.StorageDirectory, "Journal");
        Directory.CreateDirectory(journalDir);

        var fileName = $"diario-{context.NowLocal:yyyy-MM-dd}.md";
        var fullPath = Path.Combine(journalDir, fileName);

        var sb = new StringBuilder();
        if (!File.Exists(fullPath))
        {
            sb.AppendLine($"# Diario ChronoRule — {context.NowLocal:dd/MM/yyyy}");
            sb.AppendLine();
        }

        var template = string.IsNullOrWhiteSpace(action.NoteContent)
            ? "- [{time}] ({profile}) Ventana: {app} | Activo hoy: {active_min} min"
            : action.NoteContent;
        var expanded = PlaceholderExpander.Expand(template, context, ownerRule.Name);
        sb.AppendLine($"## {context.NowLocal:HH:mm:ss} · {ownerRule.Name}");
        sb.AppendLine(expanded);
        sb.AppendLine();

        await File.AppendAllTextAsync(fullPath, sb.ToString(), Encoding.UTF8, ct).ConfigureAwait(false);
        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Entrada agregada al diario {fileName}.",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["journal_path"] = fullPath,
                ["entry_text"] = expanded
            });
    }
}

internal sealed class CopyDailyStatsToClipboardActionHandler : IActionHandler
{
    private readonly IClipboardService? _clipboardService;
    private readonly IActivityRepository? _activityRepository;

    public ActionType SupportedType => ActionType.CopyDailyStatsToClipboard;

    public CopyDailyStatsToClipboardActionHandler(
        IClipboardService? clipboardService,
        IActivityRepository? activityRepository)
    {
        _clipboardService = clipboardService;
        _activityRepository = activityRepository;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_clipboardService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Servicio de portapapeles no disponible.");
        }

        DailyStatsSummary? stats = null;
        if (_activityRepository is not null)
        {
            try
            {
                stats = await _activityRepository.GetDailyStatsAsync(context.NowLocal.Date, excludeIdle: true, ct: ct).ConfigureAwait(false);
            }
            catch
            {
            }
        }

        long activeSecs = stats?.TotalActiveSeconds ?? (long)context.DailyActiveDuration.TotalSeconds;
        var ts = TimeSpan.FromSeconds(activeSecs);
        var topApps = stats is not null && stats.TopApplications.Count > 0
            ? string.Join(", ", stats.TopApplications.Take(3).Select(a => $"{a.ApplicationName} ({a.TotalSeconds / 60}m)"))
            : (context.ForegroundWindow?.ApplicationName ?? "-");

        var summary = $"ChronoRule ({context.NowLocal:dd/MM/yyyy}) | Activo: {(int)ts.TotalHours}h {ts.Minutes}m | Sesiones: {stats?.TotalSessions ?? 0} | Perfil: {(string.IsNullOrWhiteSpace(context.ActiveContextProfileName) ? "-" : context.ActiveContextProfileName)} | Top: {topApps}";
        var previousText = _clipboardService.TryGetText();
        bool ok = _clipboardService.TrySetText(summary);
        if (!ok)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Warning, "Portapapeles temporalmente ocupado.");
        }

        UndoableActionRecord? undo = previousText is not null
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.CopyDailyStatsToClipboard,
                CommandType = UndoCommandType.RestoreClipboard,
                Description = "Restaurar portapapeles anterior",
                Payload = new Dictionary<string, string> { ["previousText"] = previousText }
            }
            : null;

        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            "Resumen diario copiado al portapapeles.",
            OutputData: new(StringComparer.OrdinalIgnoreCase) { ["copied_text"] = summary },
            UndoRecord: undo);
    }
}

internal static class FileHandlerHelpers
{
    public static string EnsureUniquePath(string targetPath)
    {
        if (!File.Exists(targetPath)) return targetPath;
        var dir = Path.GetDirectoryName(targetPath) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(targetPath);
        var ext = Path.GetExtension(targetPath);
        for (int i = 1; i <= 999; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem}-{Guid.NewGuid().ToString("N")[..6]}{ext}");
    }

    public static string ResolveFileCategoryFolder(string extension)
    {
        var ext = extension.ToLowerInvariant();
        return ext switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".bmp" => "Imagenes",
            ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".md" => "Documentos",
            ".mp3" or ".wav" or ".flac" or ".mp4" or ".mkv" or ".mov" or ".avi" => "Multimedia",
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" => "Comprimidos",
            ".exe" or ".msi" or ".msix" => "Instaladores",
            ".json" or ".csv" or ".xml" or ".sql" or ".cs" or ".py" or ".ts" or ".js" => "CodigoYDatos",
            _ => "Otros"
        };
    }

    public static string EscapeIcsText(string input)
    {
        return input
            .Replace("\\", "\\\\")
            .Replace(";", "\\;")
            .Replace(",", "\\,")
            .Replace("\r\n", "\\n")
            .Replace("\n", "\\n");
    }
}
