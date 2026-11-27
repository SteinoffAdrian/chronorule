using System.Collections.Concurrent;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.Core.Automation;

internal sealed class SetSystemVolumeActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    public ActionType SupportedType => ActionType.SetSystemVolume;

    public SetSystemVolumeActionHandler(ISystemControlService? systemControlService)
    {
        _systemControlService = systemControlService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de sistema no disponible."));
        }

        int pct = Math.Clamp(action.VolumePercent, 0, 100);
        bool ok = _systemControlService.SetSystemVolume(pct, action.VolumeMute);
        var msg = action.VolumeMute ? "Audio silenciado." : $"Volumen del sistema ajustado a {pct}%.";

        return Task.FromResult(ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, msg, OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["volume_percent"] = pct.ToString(),
                ["muted"] = action.VolumeMute ? "true" : "false"
            })
            : new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo modificar el volumen del sistema."));
    }
}

internal sealed class SetScreenBrightnessActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    public ActionType SupportedType => ActionType.SetScreenBrightness;

    public SetScreenBrightnessActionHandler(ISystemControlService? systemControlService)
    {
        _systemControlService = systemControlService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de sistema no disponible."));
        }

        int pct = Math.Clamp(action.BrightnessPercent, 0, 100);
        bool ok = _systemControlService.SetScreenBrightness(pct);
        return Task.FromResult(ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, $"Brillo ajustado a {pct}%.", OutputData: new(StringComparer.OrdinalIgnoreCase) { ["brightness_percent"] = pct.ToString() })
            : new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo modificar el brillo (monitor externo o hardware sin WMI)."));
    }
}

internal sealed class LockWorkstationActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;

    public ActionType SupportedType => ActionType.LockWorkstation;

    public LockWorkstationActionHandler(
        ISystemControlService? systemControlService,
        ISettingsService settingsService,
        IConfirmationService confirmationService)
    {
        _systemControlService = systemControlService;
        _settingsService = settingsService;
        _confirmationService = confirmationService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de sistema no disponible.");
        }

        if (action.RequireConfirmation && _settingsService.Current.ConfirmDestructiveActions)
        {
            bool confirmed = await _confirmationService.ConfirmAsync(
                "Confirmar bloqueo de equipo",
                $"La regla '{ownerRule.Name}' solicita bloquear la sesión de Windows ahora.",
                ConfirmationRiskLevel.Elevated).ConfigureAwait(false);
            if (!confirmed)
            {
                return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Bloqueo cancelado por el usuario.");
            }
        }

        bool ok = _systemControlService.LockWorkstation();
        return ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, "Sesión bloqueada.")
            : new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo bloquear la sesión.");
    }
}

internal sealed class SuspendSystemActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;

    public ActionType SupportedType => ActionType.SuspendSystem;

    public SuspendSystemActionHandler(
        ISystemControlService? systemControlService,
        ISettingsService settingsService,
        IConfirmationService confirmationService)
    {
        _systemControlService = systemControlService;
        _settingsService = settingsService;
        _confirmationService = confirmationService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de sistema no disponible.");
        }

        if (action.RequireConfirmation || _settingsService.Current.ConfirmDestructiveActions)
        {
            bool confirmed = await _confirmationService.ConfirmAsync(
                "Confirmar suspensión de PC",
                $"La regla '{ownerRule.Name}' solicita suspender el equipo ahora. ¿Querés continuar?",
                ConfirmationRiskLevel.Destructive).ConfigureAwait(false);
            if (!confirmed)
            {
                return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Suspensión cancelada por el usuario.");
            }
        }

        bool ok = _systemControlService.SuspendSystem();
        return ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, "Equipo puesto en suspensión.")
            : new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo suspender el equipo.");
    }
}

internal sealed class SetPowerPlanActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    public ActionType SupportedType => ActionType.SetPowerPlan;

    public SetPowerPlanActionHandler(ISystemControlService? systemControlService)
    {
        _systemControlService = systemControlService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de sistema no disponible."));
        }

        bool ok = _systemControlService.SetPowerPlan(action.PowerPlan);
        return Task.FromResult(ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, $"Plan de energía cambiado a {action.PowerPlan}.", OutputData: new(StringComparer.OrdinalIgnoreCase) { ["power_plan"] = action.PowerPlan.ToString() })
            : new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se pudo activar el plan de energía {action.PowerPlan}."));
    }
}

internal sealed class SetFocusAssistModeActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly ISettingsService _settingsService;
    public ActionType SupportedType => ActionType.SetFocusAssistMode;

    public SetFocusAssistModeActionHandler(ISystemControlService? systemControlService, ISettingsService settingsService)
    {
        _systemControlService = systemControlService;
        _settingsService = settingsService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de sistema no disponible."));
        }

        bool previous = _settingsService.Current.FocusAssistEnabled;
        bool ok = _systemControlService.SetFocusAssist(action.FocusAssistEnable);
        var undo = ok
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.SetFocusAssistMode,
                CommandType = UndoCommandType.RestoreFocusAssist,
                Description = "Restaurar modo No molestar",
                Payload = new Dictionary<string, string>
                {
                    ["previousEnabled"] = previous ? "true" : "false"
                }
            }
            : null;

        return Task.FromResult(ok
            ? new ActionExecutionOutcome(
                ExecutionStatus.Success,
                action.FocusAssistEnable ? "Modo No molestar activado." : "Modo No molestar desactivado.",
                OutputData: new(StringComparer.OrdinalIgnoreCase) { ["focus_assist"] = action.FocusAssistEnable ? "true" : "false" },
                UndoRecord: undo)
            : new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo cambiar el estado de No molestar."));
    }
}

internal sealed class SwitchVirtualDesktopActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    public ActionType SupportedType => ActionType.SwitchVirtualDesktop;

    public SwitchVirtualDesktopActionHandler(ISystemControlService? systemControlService)
    {
        _systemControlService = systemControlService;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de sistema no disponible."));
        }

        bool ok = _systemControlService.SwitchVirtualDesktop(action.DesktopDirection);
        return Task.FromResult(ok
            ? new ActionExecutionOutcome(ExecutionStatus.Success, $"Cambio de escritorio virtual: {action.DesktopDirection}.")
            : new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo cambiar de escritorio virtual."));
    }
}

internal static class WindowMatchResolver
{
    public static (nint Hwnd, string Title, string ProcessName, string TabId, string Label) Resolve(
        ActionConfig action,
        AutomationContext context,
        IWindowDetector? windowDetector,
        bool fallbackToForegroundWhenEmpty = true)
    {
        var openWindows = context.OpenWindows.Count > 0
            ? context.OpenWindows
            : (windowDetector?.GetOpenWindows() ?? Array.Empty<OpenWindowInfo>());

        bool hasFilter = !string.IsNullOrWhiteSpace(action.ExecutablePathOrProcess) ||
                         !string.IsNullOrWhiteSpace(action.TargetWindowTitle) ||
                         !string.IsNullOrWhiteSpace(action.TargetTabId);

        if (hasFilter)
        {
            var match = openWindows.FirstOrDefault(w =>
                TextMatchHelper.MatchesWindowFilter(
                    w.ProcessName,
                    w.WindowTitle,
                    w.TabUniqueId,
                    action.ExecutablePathOrProcess,
                    action.TargetWindowTitle,
                    action.TargetTabId,
                    action.TitleMatchMode));

            if (match is not null && match.WindowHandle != nint.Zero)
            {
                return (match.WindowHandle, match.WindowTitle, match.ProcessName, match.TabUniqueId, match.DisplaySummary);
            }

            if (context.ForegroundWindow is not null &&
                TextMatchHelper.MatchesWindowFilter(
                    context.ForegroundWindow.ProcessName,
                    context.ForegroundWindow.WindowTitle,
                    context.ForegroundWindow.ResolvedTabUniqueId,
                    action.ExecutablePathOrProcess,
                    action.TargetWindowTitle,
                    action.TargetTabId,
                    action.TitleMatchMode))
            {
                var fg = context.ForegroundWindow;
                return (fg.WindowHandle, fg.WindowTitle, fg.ProcessName, fg.ResolvedTabUniqueId, $"{fg.WindowTitle} · {fg.ResolvedTabUniqueId}");
            }

            var wantedLabel = !string.IsNullOrWhiteSpace(action.TargetTabId)
                ? action.TargetTabId
                : (!string.IsNullOrWhiteSpace(action.TargetWindowTitle) ? action.TargetWindowTitle : action.ExecutablePathOrProcess);
            return (nint.Zero, string.Empty, action.ExecutablePathOrProcess, action.TargetTabId, wantedLabel);
        }

        if (fallbackToForegroundWhenEmpty && context.ForegroundWindow is not null && context.ForegroundWindow.WindowHandle != nint.Zero)
        {
            var fg = context.ForegroundWindow;
            return (fg.WindowHandle, fg.WindowTitle, fg.ProcessName, fg.ResolvedTabUniqueId, $"{fg.WindowTitle} · {fg.ResolvedTabUniqueId}");
        }

        return (nint.Zero, string.Empty, string.Empty, string.Empty, string.Empty);
    }
}

internal sealed class ArrangeWindowsGridActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly IWindowDetector? _windowDetector;

    public ActionType SupportedType => ActionType.ArrangeWindowsGrid;

    public ArrangeWindowsGridActionHandler(ISystemControlService? systemControlService, IWindowDetector? windowDetector)
    {
        _systemControlService = systemControlService;
        _windowDetector = windowDetector;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de ventanas no disponible."));
        }

        var open = (context.OpenWindows.Count > 0 ? context.OpenWindows : (_windowDetector?.GetOpenWindows() ?? Array.Empty<OpenWindowInfo>()))
            .Where(w => w.WindowHandle != nint.Zero && !SecurityGuard.IsProtectedProcess(w.ProcessName))
            .ToList();

        int arranged = _systemControlService.ArrangeWindowsGrid(open);
        return Task.FromResult(arranged > 0
            ? new ActionExecutionOutcome(ExecutionStatus.Success, $"Cuadrícula aplicada a {arranged} ventanas.", OutputData: new(StringComparer.OrdinalIgnoreCase) { ["arranged_count"] = arranged.ToString() })
            : new ActionExecutionOutcome(ExecutionStatus.Warning, "No había ventanas elegibles para organizar en cuadrícula."));
    }
}

internal sealed class MoveWindowToMonitorActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly IWindowDetector? _windowDetector;

    public ActionType SupportedType => ActionType.MoveWindowToMonitor;

    public MoveWindowToMonitorActionHandler(ISystemControlService? systemControlService, IWindowDetector? windowDetector)
    {
        _systemControlService = systemControlService;
        _windowDetector = windowDetector;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de ventanas no disponible."));
        }

        var (hwnd, title, proc, _, label) = WindowMatchResolver.Resolve(action, context, _windowDetector);
        if (hwnd == nint.Zero)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se encontró la ventana '{label}' para mover de monitor."));
        }

        var before = _systemControlService.GetWindowBounds(hwnd);
        bool ok = _systemControlService.MoveWindowToMonitor(hwnd, action.TargetMonitorIndex);

        UndoableActionRecord? undo = ok && before is not null
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.MoveWindowToMonitor,
                CommandType = UndoCommandType.RestoreWindowBounds,
                Description = $"Devolver ventana al monitor anterior: {label}",
                Payload = new Dictionary<string, string>
                {
                    ["hwnd"] = hwnd.ToInt64().ToString(),
                    ["left"] = before.Left.ToString(),
                    ["top"] = before.Top.ToString(),
                    ["width"] = before.Width.ToString(),
                    ["height"] = before.Height.ToString(),
                    ["label"] = label
                }
            }
            : null;

        return Task.FromResult(ok
            ? new ActionExecutionOutcome(
                ExecutionStatus.Success,
                $"Ventana movida al monitor #{action.TargetMonitorIndex}: {label}",
                OutputData: new(StringComparer.OrdinalIgnoreCase) { ["window_title"] = title, ["process_name"] = proc, ["monitor"] = action.TargetMonitorIndex.ToString() },
                UndoRecord: undo)
            : new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se pudo mover '{label}' al monitor #{action.TargetMonitorIndex}."));
    }
}

internal sealed class ToggleWindowAlwaysOnTopActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly IWindowDetector? _windowDetector;

    public ActionType SupportedType => ActionType.ToggleWindowAlwaysOnTop;

    public ToggleWindowAlwaysOnTopActionHandler(ISystemControlService? systemControlService, IWindowDetector? windowDetector)
    {
        _systemControlService = systemControlService;
        _windowDetector = windowDetector;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de ventanas no disponible."));
        }

        var (hwnd, title, proc, _, label) = WindowMatchResolver.Resolve(action, context, _windowDetector);
        if (hwnd == nint.Zero)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se encontró la ventana '{label}'."));
        }

        bool wasTopmost = _systemControlService.IsWindowAlwaysOnTop(hwnd);
        bool nextTopmost = !wasTopmost;
        bool ok = _systemControlService.SetWindowAlwaysOnTop(hwnd, nextTopmost);

        UndoableActionRecord? undo = ok
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.ToggleWindowAlwaysOnTop,
                CommandType = UndoCommandType.ToggleAlwaysOnTopBack,
                Description = $"Revertir fijar encima: {label}",
                Payload = new Dictionary<string, string>
                {
                    ["hwnd"] = hwnd.ToInt64().ToString(),
                    ["previousTopmost"] = wasTopmost ? "true" : "false",
                    ["label"] = label
                }
            }
            : null;

        return Task.FromResult(ok
            ? new ActionExecutionOutcome(
                ExecutionStatus.Success,
                nextTopmost ? $"Ventana fijada encima: {label}" : $"Ventana desfijada de primer plano: {label}",
                OutputData: new(StringComparer.OrdinalIgnoreCase) { ["window_title"] = title, ["process_name"] = proc, ["always_on_top"] = nextTopmost ? "true" : "false" },
                UndoRecord: undo)
            : new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se pudo alternar 'fijar encima' en '{label}'."));
    }
}

internal sealed class ResizeWindowByProfileActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly IWindowDetector? _windowDetector;

    public ActionType SupportedType => ActionType.ResizeWindowByProfile;

    public ResizeWindowByProfileActionHandler(ISystemControlService? systemControlService, IWindowDetector? windowDetector)
    {
        _systemControlService = systemControlService;
        _windowDetector = windowDetector;
    }

    public Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_systemControlService is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de ventanas no disponible."));
        }

        var (hwnd, title, proc, _, label) = WindowMatchResolver.Resolve(action, context, _windowDetector);
        if (hwnd == nint.Zero)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se encontró ninguna ventana '{label}' para redimensionar."));
        }

        var before = _systemControlService.GetWindowBounds(hwnd);
        var after = _systemControlService.ResizeWindowByProfile(hwnd, action.WindowLayout);
        if (after is null)
        {
            return Task.FromResult(new ActionExecutionOutcome(ExecutionStatus.Warning, $"No se pudo ajustar el tamaño de '{label}'."));
        }

        UndoableActionRecord? undo = before is not null
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.ResizeWindowByProfile,
                CommandType = UndoCommandType.RestoreWindowBounds,
                Description = $"Restaurar tamaño de ventana: {label}",
                Payload = new Dictionary<string, string>
                {
                    ["hwnd"] = hwnd.ToInt64().ToString(),
                    ["left"] = before.Left.ToString(),
                    ["top"] = before.Top.ToString(),
                    ["width"] = before.Width.ToString(),
                    ["height"] = before.Height.ToString(),
                    ["label"] = label
                }
            }
            : null;

        return Task.FromResult(new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Ventana '{label}' ajustada a {action.WindowLayout} ({after.Width}x{after.Height}).",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["window_title"] = title,
                ["process_name"] = proc,
                ["layout"] = action.WindowLayout.ToString()
            },
            UndoRecord: undo));
    }
}

internal sealed class ManageVpnConnectionActionHandler : IActionHandler
{
    private readonly ISystemControlService? _systemControlService;
    private readonly SecurityGuard _securityGuard;
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;

    public ActionType SupportedType => ActionType.ManageVpnConnection;

    public ManageVpnConnectionActionHandler(
        ISystemControlService? systemControlService,
        SecurityGuard securityGuard,
        ISettingsService settingsService,
        IConfirmationService confirmationService)
    {
        _systemControlService = systemControlService;
        _securityGuard = securityGuard;
        _settingsService = settingsService;
        _confirmationService = confirmationService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var check = _securityGuard.ValidateActionDefinition(action, _settingsService.Current.AllowCustomCommands, ownerRule.Id);
        if (!check.IsValid)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Configuración VPN inválida.", check.ErrorMessage);
        }

        if (_systemControlService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de red no disponible.");
        }

        if (action.RequireConfirmation && _settingsService.Current.ConfirmDestructiveActions)
        {
            bool confirmed = await _confirmationService.ConfirmAsync(
                "Confirmar cambio de VPN",
                $"La regla '{ownerRule.Name}' solicita {(action.VpnDisconnect ? "desconectar" : "conectar")} la VPN '{action.VpnName}'.",
                check.RiskLevel).ConfigureAwait(false);
            if (!confirmed)
            {
                return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Operación VPN cancelada por el usuario.");
            }
        }

        var vpn = action.VpnName.Trim();
        var (success, msg) = _systemControlService.ManageVpn(vpn, action.VpnDisconnect);
        var undo = success
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.ManageVpnConnection,
                CommandType = UndoCommandType.DisconnectVpn,
                Description = $"Revertir VPN '{vpn}'",
                Payload = new Dictionary<string, string>
                {
                    ["vpnName"] = vpn,
                    ["wasDisconnect"] = action.VpnDisconnect ? "true" : "false"
                }
            }
            : null;

        return success
            ? new ActionExecutionOutcome(ExecutionStatus.Success, msg, OutputData: new(StringComparer.OrdinalIgnoreCase) { ["vpn_name"] = vpn, ["disconnected"] = action.VpnDisconnect ? "true" : "false" }, UndoRecord: undo)
            : new ActionExecutionOutcome(ExecutionStatus.Warning, msg);
    }
}

internal sealed class BlockSiteTemporarilyActionHandler : IActionHandler
{
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> ActiveAutoUnblockTimers = new(StringComparer.OrdinalIgnoreCase);

    private readonly ISystemControlService? _systemControlService;
    private readonly SecurityGuard _securityGuard;
    private readonly ISettingsService _settingsService;
    private readonly IConfirmationService _confirmationService;
    private readonly IAppLogger _logger;

    public ActionType SupportedType => ActionType.BlockSiteTemporarily;

    public BlockSiteTemporarilyActionHandler(
        ISystemControlService? systemControlService,
        SecurityGuard securityGuard,
        ISettingsService settingsService,
        IConfirmationService confirmationService,
        IAppLogger logger)
    {
        _systemControlService = systemControlService;
        _securityGuard = securityGuard;
        _settingsService = settingsService;
        _confirmationService = confirmationService;
        _logger = logger;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        var check = _securityGuard.ValidateActionDefinition(action, _settingsService.Current.AllowCustomCommands, ownerRule.Id);
        if (!check.IsValid)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Lista de dominios inválida.", check.ErrorMessage);
        }

        if (_systemControlService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Controlador de red no disponible.");
        }

        var domains = action.BlockedDomains
            .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (action.RequireConfirmation && _settingsService.Current.ConfirmDestructiveActions)
        {
            bool confirmed = await _confirmationService.ConfirmAsync(
                "Confirmar cambio en archivo hosts",
                $"La regla '{ownerRule.Name}' solicita {(action.NetworkBlockAction == NetworkBlockAction.Block ? "bloquear" : "permitir")} {domains.Count} dominio(s): {string.Join(", ", domains)}.",
                check.RiskLevel).ConfigureAwait(false);
            if (!confirmed)
            {
                return new ActionExecutionOutcome(ExecutionStatus.Blocked, "Bloqueo temporal cancelado por el usuario.");
            }
        }

        var (success, msg) = _systemControlService.SetBlockedDomains(domains, action.NetworkBlockAction);
        if (!success)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Warning, msg);
        }

        UndoableActionRecord? undo = null;
        if (action.NetworkBlockAction == NetworkBlockAction.Block)
        {
            var domainsJoined = string.Join(",", domains);
            undo = new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.BlockSiteTemporarily,
                CommandType = UndoCommandType.UnblockSites,
                Description = $"Desbloquear {domains.Count} sitio(s)",
                Payload = new Dictionary<string, string> { ["domains"] = domainsJoined }
            };

            int mins = Math.Clamp(action.BlockDurationMinutes, 1, 1440);
            var cts = new CancellationTokenSource();
            var old = ActiveAutoUnblockTimers.AddOrUpdate("global", cts, (_, prev) => { try { prev.Cancel(); prev.Dispose(); } catch { } return cts; });
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(mins), cts.Token).ConfigureAwait(false);
                    _systemControlService.SetBlockedDomains(domains, NetworkBlockAction.Allow);
                    _logger.Info(nameof(BlockSiteTemporarilyActionHandler), $"Desbloqueo automático aplicado tras {mins} min.");
                }
                catch (OperationCanceledException)
                {
                }
            }, CancellationToken.None);
        }

        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            msg,
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["domains"] = string.Join(",", domains),
                ["action"] = action.NetworkBlockAction.ToString()
            },
            UndoRecord: undo);
    }
}

internal sealed class SwitchContextProfileActionHandler : IActionHandler
{
    private readonly IContextProfileService? _profileService;

    public ActionType SupportedType => ActionType.SwitchContextProfile;

    public SwitchContextProfileActionHandler(IContextProfileService? profileService)
    {
        _profileService = profileService;
    }

    public async Task<ActionExecutionOutcome> ExecuteAsync(ActionConfig action, AutomationRule ownerRule, AutomationContext context, CancellationToken ct)
    {
        if (_profileService is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Failed, "Servicio de perfiles de contexto no disponible.");
        }

        var previousId = _profileService.ActiveProfile?.Id;
        Guid? targetId = action.TargetContextProfileId;

        if ((!targetId.HasValue || targetId.Value == Guid.Empty) && !string.IsNullOrWhiteSpace(action.TargetContextProfileName))
        {
            var all = await _profileService.GetAllAsync(ct).ConfigureAwait(false);
            targetId = all.FirstOrDefault(p => string.Equals(p.Name.Trim(), action.TargetContextProfileName.Trim(), StringComparison.OrdinalIgnoreCase))?.Id;
        }

        if (!targetId.HasValue || targetId.Value == Guid.Empty)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Warning, "No se encontró el perfil de contexto destino.");
        }

        var activated = await _profileService.SetActiveProfileAsync(targetId, isAutomatic: false, reason: $"Regla '{ownerRule.Name}'", ct).ConfigureAwait(false);
        if (activated is null)
        {
            return new ActionExecutionOutcome(ExecutionStatus.Warning, "No se pudo activar el perfil solicitado.");
        }

        UndoableActionRecord? undo = previousId.HasValue && previousId.Value != activated.Id
            ? new UndoableActionRecord
            {
                RuleId = ownerRule.Id,
                RuleName = ownerRule.Name,
                ActionType = ActionType.SwitchContextProfile,
                CommandType = UndoCommandType.SwitchProfileBack,
                Description = $"Volver al perfil anterior",
                Payload = new Dictionary<string, string> { ["previousProfileId"] = previousId.Value.ToString() }
            }
            : null;

        return new ActionExecutionOutcome(
            ExecutionStatus.Success,
            $"Perfil cambiado a '{activated.Name}'.",
            OutputData: new(StringComparer.OrdinalIgnoreCase)
            {
                ["profile_id"] = activated.Id.ToString(),
                ["profile_name"] = activated.Name
            },
            UndoRecord: undo);
    }
}
