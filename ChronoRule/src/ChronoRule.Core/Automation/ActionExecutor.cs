using System.Diagnostics;
using System.IO;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.Core.Automation;

public sealed record ActionExecutionOutcome(
    ExecutionStatus Status,
    string Message,
    string? ErrorMessage = null,
    Dictionary<string, string>? OutputData = null,
    UndoableActionRecord? UndoRecord = null);

public interface IActionHandler
{
    ActionType SupportedType { get; }
    Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct);
}

public sealed class ActionExecutor
{
    private readonly Dictionary<ActionType, IActionHandler> _handlers = new();

    public ActionExecutor(
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        INotificationService notificationService,
        IConfirmationService confirmationService,
        IAppLogger logger,
        IWindowDetector? windowDetector = null,
        IWindowControlService? windowControlService = null,
        IClipboardService? clipboardService = null,
        IVariableService? variableService = null,
        ISystemControlService? systemControlService = null,
        IContextProfileService? contextProfileService = null,
        IActivityRepository? activityRepository = null,
        IPluginService? pluginService = null)
    {
        RegisterHandler(new OpenApplicationActionHandler(securityGuard));
        RegisterHandler(new CloseApplicationActionHandler(securityGuard, settingsService, confirmationService));
        RegisterHandler(new OpenFolderActionHandler(securityGuard));
        RegisterHandler(new OpenUrlActionHandler(securityGuard));
        RegisterHandler(new ShowNotificationActionHandler(settingsService, securityGuard, notificationService, contextProfileService));
        RegisterHandler(new WaitDelayActionHandler());
        RegisterHandler(new CustomCommandActionHandler(securityGuard, settingsService, confirmationService, logger));
        RegisterHandler(new WindowControlActionHandler(ActionType.FocusWindow, windowDetector, windowControlService));
        RegisterHandler(new WindowControlActionHandler(ActionType.MinimizeWindow, windowDetector, windowControlService));
        RegisterHandler(new WindowControlActionHandler(ActionType.MaximizeWindow, windowDetector, windowControlService));
        RegisterHandler(new WindowControlActionHandler(ActionType.CloseWindowByTitle, windowDetector, windowControlService));
        RegisterHandler(new CopyToClipboardActionHandler(clipboardService));
        RegisterHandler(new WriteNoteToFileActionHandler(settingsService));
        RegisterHandler(new PlaySystemSoundActionHandler());
        RegisterHandler(new TriggerRuleActionHandler());
        RegisterHandler(new VariableActionHandler(ActionType.SetVariable, variableService));
        RegisterHandler(new VariableActionHandler(ActionType.IncrementCounter, variableService));
        RegisterHandler(new VariableActionHandler(ActionType.ResetDailyState, variableService));

        // v4 Part 3: System (7)
        RegisterHandler(new SetSystemVolumeActionHandler(systemControlService));
        RegisterHandler(new SetScreenBrightnessActionHandler(systemControlService));
        RegisterHandler(new LockWorkstationActionHandler(systemControlService, settingsService, confirmationService));
        RegisterHandler(new SuspendSystemActionHandler(systemControlService, settingsService, confirmationService));
        RegisterHandler(new SetPowerPlanActionHandler(systemControlService));
        RegisterHandler(new SetFocusAssistModeActionHandler(systemControlService, settingsService));
        RegisterHandler(new SwitchVirtualDesktopActionHandler(systemControlService));

        // v4 Part 3: Window layout (4)
        RegisterHandler(new ArrangeWindowsGridActionHandler(systemControlService, windowDetector));
        RegisterHandler(new MoveWindowToMonitorActionHandler(systemControlService, windowDetector));
        RegisterHandler(new ToggleWindowAlwaysOnTopActionHandler(systemControlService, windowDetector));
        RegisterHandler(new ResizeWindowByProfileActionHandler(systemControlService, windowDetector));

        // v4 Part 3: Files (6)
        RegisterHandler(new MoveFileActionHandler());
        RegisterHandler(new CopyFileActionHandler());
        RegisterHandler(new RenameFileActionHandler());
        RegisterHandler(new OrganizeFolderByRulesActionHandler());
        RegisterHandler(new CreateDailyFolderActionHandler());
        RegisterHandler(new CleanTempFilesActionHandler(settingsService, confirmationService));

        // v4 Part 3: Network (2)
        RegisterHandler(new ManageVpnConnectionActionHandler(systemControlService, securityGuard, settingsService, confirmationService));
        RegisterHandler(new BlockSiteTemporarilyActionHandler(systemControlService, securityGuard, settingsService, confirmationService, logger));

        // v4 Part 3: Communication (3)
        RegisterHandler(new SendWebhookActionHandler(securityGuard, settingsService));
        RegisterHandler(new SendEmailSummaryActionHandler(settingsService));
        RegisterHandler(new WriteCalendarEventActionHandler(settingsService));

        // v4 Part 3: Text & Captures (3)
        RegisterHandler(new CaptureWindowScreenshotActionHandler(systemControlService, windowDetector, settingsService));
        RegisterHandler(new WriteDailyJournalTemplateActionHandler(settingsService));
        RegisterHandler(new CopyDailyStatsToClipboardActionHandler(clipboardService, activityRepository));

        // v4 Part 3: Context Profile (1)
        RegisterHandler(new SwitchContextProfileActionHandler(contextProfileService));

        // v4 Part 4: Plugins (1)
        RegisterHandler(new PluginActionHandler(pluginService, securityGuard, settingsService, confirmationService));
    }

    public void RegisterHandler(IActionHandler handler)
    {
        _handlers[handler.SupportedType] = handler;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (!_handlers.TryGetValue(action.Type, out var handler))
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Acción no soportada.", $"No existe manejador para {action.Type}.");
        }

        return await handler.ExecuteAsync(action, ownerRule, context, ct).ConfigureAwait(false);
    }
}

internal sealed class OpenApplicationActionHandler : IActionHandler
{
    private readonly SecurityGuard _securityGuard;
    public ActionType SupportedType => ActionType.OpenApplication;

    public OpenApplicationActionHandler(SecurityGuard securityGuard)
    {
        _securityGuard = securityGuard;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var check = _securityGuard.ValidateExecutablePath(action.ExecutablePathOrProcess);
        if (!check.IsValid)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Ejecución bloqueada.", check.ErrorMessage));
        }

        var target = action.ExecutablePathOrProcess.Trim().Trim('"');
        var expandedArgs = PlaceholderExpander.Expand(action.Arguments ?? string.Empty, context, ownerRule.Name);
        var psi = new ProcessStartInfo
        {
            FileName = target,
            Arguments = expandedArgs,
            UseShellExecute = true,
            Verb = string.Empty
        };

        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
        {
            psi.WorkingDirectory = dir;
        }

        using var proc = Process.Start(psi);
        var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["executable"] = target,
            ["arguments"] = expandedArgs,
            ["launched"] = "true"
        };
        if (proc is not null)
        {
            try { outputs["pid"] = proc.Id.ToString(); } catch { }
        }

        return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Success, $"Aplicación iniciada: {target}", OutputData: outputs));
    }
}

internal sealed class CloseApplicationActionHandler : IActionHandler
{
    private readonly SecurityGuard _securityGuard;
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;

    public ActionType SupportedType => ActionType.CloseApplication;

    public CloseApplicationActionHandler(
        SecurityGuard securityGuard,
        ISettingsService settingsService,
        IConfirmationService confirmationService)
    {
        _securityGuard = securityGuard;
        _settingsService = settingsService;
        _confirmationService = confirmationService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var check = _securityGuard.ValidateCloseProcessTarget(action.ExecutablePathOrProcess, action.AllowForceKillOnTimeout);
        if (!check.IsValid)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Cierre bloqueado por seguridad.", check.ErrorMessage);
        }

        var targetName = SecurityGuard.NormalizeProcessName(action.ExecutablePathOrProcess);
        var processes = Process.GetProcessesByName(targetName);

        if (processes.Length == 0)
        {
            return new ActionExecutionOutcome(
                ExecutionStatus.Success,
                $"El proceso '{targetName}' no estaba en ejecución.",
                OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["process_name"] = targetName,
                    ["closed_count"] = "0"
                });
        }

        // Capture executable path prior to exit for optional Undo support
        string? capturedExePath = null;
        foreach (var proc in processes)
        {
            try
            {
                capturedExePath = proc.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(capturedExePath)) break;
            }
            catch
            {
            }
        }

        try
        {
            int gracefulSent = 0;
            foreach (var proc in processes)
            {
                try
                {
                    if (proc.CloseMainWindow())
                    {
                        gracefulSent++;
                    }
                    else if (proc.MainWindowHandle != nint.Zero)
                    {
                        NativeMethods.PostMessageW(proc.MainWindowHandle, NativeMethods.WmClose, nint.Zero, nint.Zero);
                        gracefulSent++;
                    }
                }
                catch
                {
                }
            }

            var deadline = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                if (processes.All(p => p.HasExited))
                {
                    return BuildSuccessOutcome(ownerRule, targetName, processes.Length, capturedExePath, forceKilled: false);
                }
                await Task.Delay(250, ct).ConfigureAwait(false);
            }

            var remaining = processes.Where(p => !p.HasExited).ToList();
            if (remaining.Count == 0)
            {
                return BuildSuccessOutcome(ownerRule, targetName, processes.Length, capturedExePath, forceKilled: false);
            }

            if (!action.AllowForceKillOnTimeout)
            {
                return new ActionExecutionOutcome(
                    ExecutionStatus.Warning,
                    $"Se solicitó el cierre normal de '{targetName}' ({gracefulSent} ventanas), pero sigue abierto y el cierre forzado no está autorizado.",
                    OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["process_name"] = targetName,
                        ["closed_count"] = (processes.Length - remaining.Count).ToString(),
                        ["remaining_count"] = remaining.Count.ToString()
                    });
            }

            if (_settingsService.Current.ConfirmDestructiveActions)
            {
                bool confirmed = await _confirmationService.ConfirmAsync(
                    "Confirmar cierre forzado",
                    $"La aplicación '{targetName}' no respondió al cierre normal. ¿Deseás forzar su finalización? Podrían perderse datos no guardados.",
                    ConfirmationRiskLevel.Destructive).ConfigureAwait(false);

                if (!confirmed)
                {
                    return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Cierre forzado cancelado por el usuario.");
                }
            }

            foreach (var proc in remaining)
            {
                try
                {
                    proc.Kill(entireProcessTree: false);
                }
                catch
                {
                }
            }

            return BuildSuccessOutcome(ownerRule, targetName, processes.Length, capturedExePath, forceKilled: true);
        }
        finally
        {
            foreach (var proc in processes)
            {
                proc.Dispose();
            }
        }
    }

    private static ActionExecutionOutcome BuildSuccessOutcome(
        AutomationRule ownerRule,
        string targetName,
        int closedCount,
        string? exePath,
        bool forceKilled)
    {
        UndoableActionRecord? undo = null;
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            undo = new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.CloseApplication,
                CommandType = UndoCommandType.ReopenProcess,
                Description = $"Reabrir {targetName}",
                Payload = new Dictionary<string, string>
                {
                    ["executablePath"] = exePath,
                    ["processName"] = targetName
                }
            };
        }

        return new ActionExecutionOutcome(
            forceKilled ? ExecutionStatus.Warning : ExecutionStatus.Success,
            forceKilled
                ? $"Proceso '{targetName}' cerrado tras confirmación."
                : $"Aplicación '{targetName}' cerrada correctamente.",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["process_name"] = targetName,
                ["closed_count"] = closedCount.ToString(),
                ["force_killed"] = forceKilled ? "true" : "false"
            },
            UndoRecord: undo);
    }
}

internal sealed class OpenFolderActionHandler : IActionHandler
{
    private readonly SecurityGuard _securityGuard;
    public ActionType SupportedType => ActionType.OpenFolder;

    public OpenFolderActionHandler(SecurityGuard securityGuard)
    {
        _securityGuard = securityGuard;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var check = _securityGuard.ValidateFolderPath(action.FolderPath);
        if (!check.IsValid)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "Carpeta inválida.", check.ErrorMessage));
        }

        var expanded = PlaceholderExpander.Expand(action.FolderPath.Trim(), context, ownerRule.Name);
        var path = Environment.ExpandEnvironmentVariables(expanded);
        if (!Directory.Exists(path))
        {
            return Task.FromResult(new ActionExecutionOutcome(
                ExecutionStatus.Failed,
                "Carpeta no encontrada.",
                $"No existe la ruta '{path}'.",
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["folder_path"] = path,
                    ["exists"] = "false"
                }));
        }

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{path}\"",
            UseShellExecute = true
        });

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Carpeta abierta: {path}",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["folder_path"] = path,
                ["exists"] = "true"
            }));
    }
}

internal sealed class OpenUrlActionHandler : IActionHandler
{
    private readonly SecurityGuard _securityGuard;
    public ActionType SupportedType => ActionType.OpenUrl;

    public OpenUrlActionHandler(SecurityGuard securityGuard)
    {
        _securityGuard = securityGuard;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var expandedUrl = PlaceholderExpander.Expand(action.Url, context, ownerRule.Name).Trim();
        var check = _securityGuard.ValidateUrl(expandedUrl);
        if (!check.IsValid)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Blocked, "URL bloqueada.", check.ErrorMessage));
        }

        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = expandedUrl,
            UseShellExecute = true
        });

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Enlace abierto: {expandedUrl}",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["url"] = expandedUrl
            }));
    }
}

internal sealed class ShowNotificationActionHandler : IActionHandler
{
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private readonly INotificationService _notificationService;
    private readonly IContextProfileService? _contextProfileService;

    public ActionType SupportedType => ActionType.ShowNotification;

    public ShowNotificationActionHandler(
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        INotificationService notificationService,
        IContextProfileService? contextProfileService = null)
    {
        _settingsService = settingsService;
        _securityGuard = securityGuard;
        _notificationService = notificationService;
        _contextProfileService = contextProfileService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (!_settingsService.Current.EnableNotifications)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Skipped, "Notificaciones deshabilitadas en configuración."));
        }

        if (!context.IsManualTest &&
            (_settingsService.Current.FocusAssistEnabled || _contextProfileService?.ActiveProfile?.SuppressNotifications == true))
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Skipped, "Notificación omitida: modo No molestar o perfil silencioso activo."));
        }

        if (!context.IsManualTest &&
            !ownerRule.BypassGlobalRateLimit &&
            !_securityGuard.TryAcquireNotificationSlot(_settingsService.Current.MaxNotificationsPerHour, context.NowUtc))
        {
            return Task.FromResult(new ActionExecutionOutcome(
                ExecutionStatus.Skipped,
                $"Notificación omitida: límite global por hora ({_settingsService.Current.MaxNotificationsPerHour}) alcanzado."));
        }

        var rawTitle = string.IsNullOrWhiteSpace(action.NotificationTitle) ? "ChronoRule" : action.NotificationTitle;
        var title = PlaceholderExpander.Expand(rawTitle, context, ownerRule.Name);
        var message = PlaceholderExpander.Expand(action.NotificationMessage ?? string.Empty, context, ownerRule.Name);
        _notificationService.ShowNotification(title, message);

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Notificación enviada: {title}",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["title"] = title,
                ["message"] = message
            }));
    }
}

internal sealed class WaitDelayActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.WaitDelay;

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        int seconds = Math.Clamp(action.DelaySeconds, 1, 3600);
        await Task.Delay(TimeSpan.FromSeconds(seconds), ct).ConfigureAwait(false);
        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Espera completada ({seconds}s).",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["delay_seconds"] = seconds.ToString()
            });
    }
}

internal sealed class CustomCommandActionHandler : IActionHandler
{
    private readonly SecurityGuard _securityGuard;
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;
    private readonly IAppLogger _logger;

    public ActionType SupportedType => ActionType.CustomCommand;

    public CustomCommandActionHandler(
        SecurityGuard securityGuard,
        ISettingsService settingsService,
        IConfirmationService confirmationService,
        IAppLogger logger)
    {
        _securityGuard = securityGuard;
        _settingsService = settingsService;
        _confirmationService = confirmationService;
        _logger = logger;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var check = _securityGuard.ValidateCustomCommand(action.CommandText, _settingsService.Current.AllowCustomCommands);
        if (!check.IsValid)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Comando personalizado bloqueado.", check.ErrorMessage);
        }

        if (action.RequireConfirmation || _settingsService.Current.ConfirmDestructiveActions)
        {
            bool confirmed = await _confirmationService.ConfirmAsync(
                "Confirmar comando personalizado",
                $"Se solicita ejecutar el siguiente comando:\n\n{action.CommandText}\n\n¿Deseás autorizar esta ejecución?",
                check.RiskLevel).ConfigureAwait(false);

            if (!confirmed)
            {
                return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Comando cancelado por el usuario.");
            }
        }

        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c {action.CommandText}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (!string.IsNullOrWhiteSpace(action.WorkingDirectory) && Directory.Exists(action.WorkingDirectory))
        {
            psi.WorkingDirectory = action.WorkingDirectory;
        }

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException("No se pudo iniciar cmd.exe.");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(30));

        await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        string stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);
        string stderr = await proc.StandardError.ReadToEndAsync(timeoutCts.Token).ConfigureAwait(false);

        var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["exit_code"] = proc.ExitCode.ToString(),
            ["stdout"] = stdout.Trim()
        };

        if (proc.ExitCode != 0)
        {
            _logger.Warning(nameof(CustomCommandActionHandler), $"Comando terminó con código {proc.ExitCode}: {stderr}");
            return new ActionExecutionOutcome(
                ExecutionStatus.Failed,
                $"Comando falló (ExitCode {proc.ExitCode}).",
                string.IsNullOrWhiteSpace(stderr) ? $"ExitCode {proc.ExitCode}" : stderr.Trim(),
                outputs);
        }

        return new ActionExecutionOutcome(ExecutionStatus.Success, "Comando ejecutado correctamente.", OutputData: outputs);
    }
}

internal sealed class WindowControlActionHandler : IActionHandler
{
    private readonly IWindowDetector? _windowDetector;
    private readonly IWindowControlService? _windowControlService;

    public ActionType SupportedType { get; }

    public WindowControlActionHandler(
        ActionType type,
        IWindowDetector? windowDetector,
        IWindowControlService? windowControlService)
    {
        SupportedType = type;
        _windowDetector = windowDetector;
        _windowControlService = windowControlService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_windowControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de ventanas no disponible."));
        }

        var openWindows = context.OpenWindows.Count > 0
            ? context.OpenWindows
            : (_windowDetector?.GetOpenWindows() ?? Array.Empty<OpenWindowInfo>());

        OpenWindowInfo? match = openWindows.FirstOrDefault(w =>
            TextMatchHelper.MatchesWindowFilter(
                w.ProcessName,
                w.WindowTitle,
                w.TabUniqueId,
                action.ExecutablePathOrProcess,
                action.TargetWindowTitle,
                action.TargetTabId,
                action.TitleMatchMode));

        nint hwnd = match?.WindowHandle ?? nint.Zero;
        string matchedTitle = match?.WindowTitle ?? string.Empty;
        string matchedProc = match?.ProcessName ?? action.ExecutablePathOrProcess;
        string matchedTabId = match?.TabUniqueId ?? action.TargetTabId;
        string matchedLabel = match?.DisplaySummary ?? (!string.IsNullOrWhiteSpace(action.TargetTabId) ? action.TargetTabId : action.TargetWindowTitle);

        if (hwnd == nint.Zero &&
            context.ForegroundWindow is not null &&
            TextMatchHelper.MatchesWindowFilter(
                context.ForegroundWindow.ProcessName,
                context.ForegroundWindow.WindowTitle,
                context.ForegroundWindow.ResolvedTabUniqueId,
                action.ExecutablePathOrProcess,
                action.TargetWindowTitle,
                action.TargetTabId,
                action.TitleMatchMode))
        {
            hwnd = context.ForegroundWindow.WindowHandle;
            matchedTitle = context.ForegroundWindow.WindowTitle;
            matchedProc = context.ForegroundWindow.ProcessName;
            matchedTabId = context.ForegroundWindow.ResolvedTabUniqueId;
            matchedLabel = $"{matchedTitle} · {matchedTabId}";
        }

        if (hwnd == nint.Zero)
        {
            return Task.FromResult(new ActionExecutionOutcome(
                ExecutionStatus.Warning,
                $"No se encontró ninguna ventana o pestaña abierta que coincida con '{matchedLabel}'.",
                OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["window_found"] = "false"
                }));
        }

        if (SupportedType == ActionType.CloseWindowByTitle &&
            SecurityGuard.IsProtectedProcess(matchedProc))
        {
            return Task.FromResult(new ActionExecutionOutcome(
                ExecutionStatus.Blocked,
                $"Cierre bloqueado para proceso protegido del sistema '{matchedProc}'."));
        }

        bool wasMinimized = _windowControlService.IsWindowMinimized(hwnd);

        bool ok = SupportedType switch
        {
            ActionType.FocusWindow => _windowControlService.FocusWindow(hwnd),
            ActionType.MinimizeWindow => _windowControlService.MinimizeWindow(hwnd),
            ActionType.MaximizeWindow => _windowControlService.MaximizeWindow(hwnd),
            ActionType.CloseWindowByTitle => _windowControlService.CloseWindow(hwnd),
            _ => false
        };

        UndoableActionRecord? undo = null;
        if (ok && SupportedType is ActionType.FocusWindow or ActionType.MinimizeWindow or ActionType.MaximizeWindow)
        {
            string revertAction = SupportedType == ActionType.MinimizeWindow
                ? "Restore"
                : (wasMinimized ? "Minimize" : "Restore");

            undo = new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = SupportedType,
                CommandType = UndoCommandType.RestoreWindowState,
                Description = $"Restaurar ventana: {matchedLabel}",
                Payload = new Dictionary<string, string>
                {
                    ["hwnd"] = hwnd.ToInt64().ToString(),
                    ["revertAction"] = revertAction,
                    ["label"] = matchedLabel
                }
            };
        }

        var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["window_found"] = "true",
            ["window_title"] = matchedTitle,
            ["process_name"] = matchedProc,
            ["tab_id"] = matchedTabId,
            ["action"] = SupportedType.ToString()
        };

        return Task.FromResult(ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, $"Acción {SupportedType} ejecutada sobre: {matchedLabel}", OutputData: outputs, UndoRecord: undo)
            : new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se pudo aplicar {SupportedType} sobre: {matchedLabel}", OutputData: outputs));
    }
}

internal sealed class CopyToClipboardActionHandler : IActionHandler
{
    private readonly IClipboardService? _clipboardService;
    public ActionType SupportedType => ActionType.CopyToClipboard;

    public CopyToClipboardActionHandler(IClipboardService? clipboardService)
    {
        _clipboardService = clipboardService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_clipboardService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Servicio de portapapeles no disponible."));
        }

        var previousText = _clipboardService.TryGetText();
        var text = PlaceholderExpander.Expand(action.ClipboardText, context, ownerRule.Name);
        bool ok = _clipboardService.TrySetText(text);

        if (!ok)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Warning, "El portapapeles estaba ocupado temporalmente."));
        }

        UndoableActionRecord? undo = previousText is not null
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.CopyToClipboard,
                CommandType = UndoCommandType.RestoreClipboard,
                Description = "Restaurar portapapeles anterior",
                Payload = new Dictionary<string, string>
                {
                    ["previousText"] = previousText
                }
            }
            : null;

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            "Texto dinámico copiado al portapapeles.",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["copied_text"] = text,
                ["length"] = text.Length.ToString()
            },
            UndoRecord: undo));
    }
}

internal sealed class WriteNoteToFileActionHandler : IActionHandler
{
    private readonly ISettingsService _settingsService;
    public ActionType SupportedType => ActionType.WriteNoteToFile;

    public WriteNoteToFileActionHandler(ISettingsService settingsService)
    {
        _settingsService = settingsService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var notesDir = Path.Combine(_settingsService.Current.StorageDirectory, "Notes");
        Directory.CreateDirectory(notesDir);

        var safeFileName = string.IsNullOrWhiteSpace(action.NoteFileName)
            ? "bitacora.txt"
            : Path.GetFileName(action.NoteFileName.Trim());
        if (string.IsNullOrWhiteSpace(safeFileName))
        {
            safeFileName = "bitacora.txt";
        }

        var fullPath = Path.Combine(notesDir, safeFileName);
        var expanded = PlaceholderExpander.Expand(action.NoteContent, context, ownerRule.Name);
        var line = $"[{context.NowLocal:yyyy-MM-dd HH:mm:ss}] {expanded}{Environment.NewLine}";
        await File.AppendAllTextAsync(fullPath, line, ct).ConfigureAwait(false);

        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Nota guardada en {safeFileName}",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["file_path"] = fullPath,
                ["note_text"] = expanded
            });
    }
}

internal sealed class PlaySystemSoundActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.PlaySystemSound;

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                NativeMethods.MessageBeep(0x00000040);
            }
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Success, "Sonido de alerta reproducido."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo reproducir el sonido.", ex.Message));
        }
    }
}

internal sealed class TriggerRuleActionHandler : IActionHandler
{
    public ActionType SupportedType => ActionType.TriggerRule;

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (!action.TargetRuleId.HasValue || context.TriggerRuleCallback is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Regla destino no configurada.");
        }

        var nextContext = new AutomationContext
        {
            NowLocal = context.NowLocal,
            NowUtc = context.NowUtc,
            TriggerSource = $"Encadenada desde '{ownerRule.Name}'",
            TriggerProcessName = context.TriggerProcessName,
            ForegroundWindow = context.ForegroundWindow,
            TriggerWindow = context.TriggerWindow,
            RunningProcesses = context.RunningProcesses,
            OpenWindows = context.OpenWindows,
            IsUserIdle = context.IsUserIdle,
            IdleDuration = context.IdleDuration,
            ContinuousActivity = context.ContinuousActivity,
            DailyActiveDuration = context.DailyActiveDuration,
            IsManualTest = false,
            RecursionDepth = context.RecursionDepth + 1,
            VisitedRuleIds = new HashSet<Guid>(context.VisitedRuleIds),
            TriggerRuleCallback = context.TriggerRuleCallback,
            VariableService = context.VariableService,
            ActiveContextProfileId = context.ActiveContextProfileId,
            ActiveContextProfileName = context.ActiveContextProfileName,
            CurrentWifiSsid = context.CurrentWifiSsid,
            IsWifiConnected = context.IsWifiConnected,
            IsOnBattery = context.IsOnBattery,
            BatteryPercent = context.BatteryPercent,
            ExternalMonitorCount = context.ExternalMonitorCount,
            IsCameraActive = context.IsCameraActive,
            IsMicrophoneActive = context.IsMicrophoneActive,
            TriggerFilePath = context.TriggerFilePath,
            TriggerDriveLetter = context.TriggerDriveLetter,
            ClipboardPreview = context.ClipboardPreview
        };

        var log = await context.TriggerRuleCallback(action.TargetRuleId.Value, nextContext, ct).ConfigureAwait(false);
        var outputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["chained_rule"] = log.RuleName,
            ["chained_status"] = log.Status.ToString(),
            ["chained_message"] = log.ResultMessage
        };

        return log.Status == ExecutionStatus.Success || log.Status == ExecutionStatus.Warning
            ? new ActionExecutionOutcome(log.Status, $"Regla encadenada '{log.RuleName}': {log.Status}", OutputData: outputs)
            : new ActionExecutionOutcome(log.Status, $"Regla encadenada '{log.RuleName}' omitida/bloqueada.", log.ErrorMessage, outputs);
    }
}

internal sealed class VariableActionHandler : IActionHandler
{
    private readonly IVariableService? _variableService;

    public ActionType SupportedType { get; }

    public VariableActionHandler(ActionType type, IVariableService? variableService)
    {
        SupportedType = type;
        _variableService = variableService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var varService = _variableService ?? context.VariableService;
        if (varService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Servicio de variables no disponible.");
        }

        if (SupportedType == ActionType.ResetDailyState)
        {
            await varService.ResetDailyStateAsync(ct).ConfigureAwait(false);
            return new ActionExecutionOutcome(
                ExecutionStatus.Success,
                "Variables diarias reiniciadas.",
                OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["daily_reset"] = "true"
                });
        }

        if (string.IsNullOrWhiteSpace(action.VariableKey))
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Nombre de variable vacío.");
        }

        var key = action.VariableKey.Trim();
        var ruleScopeId = action.VariableScope == VariableScope.Rule ? ownerRule.Id : (Guid?)null;
        var previous = await varService.GetAsync(action.VariableScope, key, ruleScopeId, ct).ConfigureAwait(false);

        var op = SupportedType == ActionType.IncrementCounter
            ? VariableOperation.Increment
            : action.VariableOperation;

        var rawOperand = SupportedType == ActionType.IncrementCounter && string.IsNullOrWhiteSpace(action.VariableValue)
            ? "1"
            : PlaceholderExpander.Expand(action.VariableValue, context, ownerRule.Name);

        var updated = await varService.MutateAsync(
            action.VariableScope,
            key,
            action.VariableDataType,
            op,
            rawOperand,
            ruleScopeId,
            ct).ConfigureAwait(false);

        var undo = new UndoableActionRecord
        {
            RuleId = ownerRule.Id,
            RuleName = ownerRule.Name,
            ActionType = SupportedType,
            CommandType = UndoCommandType.RestoreVariable,
            Description = $"Revertir variable {action.VariableScope}.{key}",
            Payload = new Dictionary<string, string>
            {
                ["key"] = key,
                ["scope"] = action.VariableScope.ToString(),
                ["dataType"] = (previous?.DataType ?? updated.DataType).ToString(),
                ["existed"] = previous is not null ? "true" : "false",
                ["previousValue"] = previous?.Value ?? string.Empty
            }
        };

        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"{action.VariableScope}.{key} = {updated.Value}",
            OutputData: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["variable_key"] = key,
                ["variable_scope"] = action.VariableScope.ToString(),
                ["value"] = updated.Value,
                ["previous_value"] = previous?.Value ?? string.Empty
            },
            UndoRecord: undo);
    }
}

internal sealed class PluginActionHandler : IActionHandler
{
    private readonly IPluginService? _pluginService;
    private readonly SecurityGuard _securityGuard;
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;

    public ActionType SupportedType => ActionType.PluginAction;

    public PluginActionHandler(
        IPluginService? pluginService,
        SecurityGuard securityGuard,
        ISettingsService settingsService,
        IConfirmationService confirmationService)
    {
        _pluginService = pluginService;
        _securityGuard = securityGuard;
        _settingsService = settingsService;
        _confirmationService = confirmationService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_pluginService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Servicio de complementos no disponible.");
        }

        var check = _securityGuard.ValidateActionDefinition(action, _settingsService.Current.AllowCustomCommands, ownerRule.Id);
        if (!check.IsValid)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Acción de complemento bloqueada.", check.ErrorMessage);
        }

        var plugin = _pluginService.GetApprovedPlugins()
            .FirstOrDefault(p => string.Equals(p.Manifest.PluginId, action.PluginId, StringComparison.OrdinalIgnoreCase));
        if (plugin is null)
        {
            return new ActionExecutionOutcome(
                ExecutionStatus.Blocked,
                $"Complemento '{action.PluginId}' no aprobado o alterado.");
        }

        if (plugin.Manifest.RequiredPermissions.Contains(PluginPermission.RunExternalProcess) &&
            !_settingsService.Current.AllowCustomCommands)
        {
            return new ActionExecutionOutcome(
                ExecutionStatus.Blocked,
                "El complemento requiere permisos de proceso externo, deshabilitados en Ajustes.");
        }

        if ((action.RequireConfirmation || _settingsService.Current.ConfirmDestructiveActions) &&
            plugin.Manifest.RequiredPermissions.Any(p => p is PluginPermission.RunExternalProcess or PluginPermission.ModifyFiles or PluginPermission.NetworkHttp))
        {
            bool confirmed = await _confirmationService.ConfirmAsync(
                "Confirmar acción de complemento",
                $"La regla '{ownerRule.Name}' ejecutará '{plugin.Manifest.Name} / {action.PluginComponentId}'. ¿Autorizás?",
                plugin.Manifest.RequiredPermissions.Contains(PluginPermission.RunExternalProcess)
                    ? ConfirmationRiskLevel.Destructive
                    : ConfirmationRiskLevel.Elevated).ConfigureAwait(false);
            if (!confirmed)
            {
                return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Acción de complemento cancelada por el usuario.");
            }
        }

        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["app"] = context.ForegroundWindow?.ApplicationName ?? context.TriggerWindow?.ApplicationName ?? string.Empty,
            ["process"] = context.ForegroundWindow?.ProcessName ?? context.TriggerProcessName ?? string.Empty,
            ["tab"] = context.ForegroundWindow?.WindowTitle ?? context.TriggerWindow?.WindowTitle ?? string.Empty,
            ["tab_id"] = context.ForegroundWindow?.ResolvedTabUniqueId ?? string.Empty,
            ["rule"] = ownerRule.Name,
            ["profile"] = context.ActiveContextProfileName ?? string.Empty,
            ["time"] = context.NowLocal.ToString("HH:mm:ss"),
            ["date"] = context.NowLocal.ToString("dd/MM/yyyy")
        };
        foreach (var kv in action.PluginParameters)
        {
            tokens[$"param.{kv.Key}"] = PlaceholderExpander.Expand(kv.Value, context, ownerRule.Name);
        }

        var result = await _pluginService.ExecutePluginActionAsync(action, ownerRule, tokens, ct).ConfigureAwait(false);
        return new ActionExecutionOutcome(result.Status, result.Message, OutputData: result.Outputs);
    }
}
