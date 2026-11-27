using System.Diagnostics;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class UndoService : IUndoService
{
    private readonly IWindowControlService _windowControlService;
    private readonly IClipboardService _clipboardService;
    private readonly IVariableService _variableService;
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private readonly IAppLogger _logger;
    private readonly ISystemControlService? _systemControlService;
    private readonly IContextProfileService? _contextProfileService;

    private readonly object _sync = new();
    private readonly List<UndoableActionRecord> _records = new();

    public event EventHandler? UndoHistoryChanged;

    public bool HasAvailableUndoActions
    {
        get
        {
            lock (_sync)
            {
                PurgeExpiredLocked();
                return _records.Any(r => !r.IsUndone);
            }
        }
    }

    public UndoService(
        IWindowControlService windowControlService,
        IClipboardService clipboardService,
        IVariableService variableService,
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        IAppLogger logger,
        ISystemControlService? systemControlService = null,
        IContextProfileService? contextProfileService = null)
    {
        _windowControlService = windowControlService;
        _clipboardService = clipboardService;
        _variableService = variableService;
        _settingsService = settingsService;
        _securityGuard = securityGuard;
        _logger = logger;
        _systemControlService = systemControlService;
        _contextProfileService = contextProfileService;
    }

    public void RegisterUndoAction(UndoableActionRecord record)
    {
        if (!_settingsService.Current.UndoEnabled)
        {
            return;
        }

        if (record.ExpiresAtUtc == default)
        {
            int mins = Math.Clamp(_settingsService.Current.UndoWindowMinutes, 1, 240);
            record.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(mins);
        }

        lock (_sync)
        {
            PurgeExpiredLocked();
            _records.Insert(0, record);
            if (_records.Count > 150)
            {
                _records.RemoveRange(150, _records.Count - 150);
            }
        }

        UndoHistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RegisterUndoActions(IEnumerable<UndoableActionRecord> records)
    {
        if (!_settingsService.Current.UndoEnabled)
        {
            return;
        }

        int mins = Math.Clamp(_settingsService.Current.UndoWindowMinutes, 1, 240);
        bool added = false;

        lock (_sync)
        {
            PurgeExpiredLocked();
            foreach (var r in records)
            {
                if (r.ExpiresAtUtc == default)
                {
                    r.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(mins);
                }
                _records.Insert(0, r);
                added = true;
            }
            if (_records.Count > 150)
            {
                _records.RemoveRange(150, _records.Count - 150);
            }
        }

        if (added)
        {
            UndoHistoryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public IReadOnlyList<UndoableActionRecord> GetAvailableUndoActions()
    {
        lock (_sync)
        {
            PurgeExpiredLocked();
            return _records.Where(r => !r.IsUndone).ToList();
        }
    }

    public void PurgeExpired()
    {
        bool changed;
        lock (_sync)
        {
            changed = PurgeExpiredLocked();
        }
        if (changed)
        {
            UndoHistoryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<UndoExecutionResult> UndoByIdAsync(Guid undoId, CancellationToken ct = default)
    {
        UndoableActionRecord? target;
        lock (_sync)
        {
            PurgeExpiredLocked();
            target = _records.FirstOrDefault(r => r.Id == undoId && !r.IsUndone);
        }

        if (target is null)
        {
            return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NotAvailable"));
        }

        var result = await ExecuteUndoRecordAsync(target, ct).ConfigureAwait(false);
        if (result.Success)
        {
            target.IsUndone = true;
            UndoHistoryChanged?.Invoke(this, EventArgs.Empty);
        }
        return result;
    }

    public async Task<UndoExecutionResult> UndoLatestAsync(CancellationToken ct = default)
    {
        UndoableActionRecord? target;
        lock (_sync)
        {
            PurgeExpiredLocked();
            target = _records.FirstOrDefault(r => !r.IsUndone);
        }

        if (target is null)
        {
            return new UndoExecutionResult(false, LocalizationManager.Get("Undo_Empty"));
        }

        var result = await ExecuteUndoRecordAsync(target, ct).ConfigureAwait(false);
        if (result.Success)
        {
            target.IsUndone = true;
            UndoHistoryChanged?.Invoke(this, EventArgs.Empty);
        }
        return result;
    }

    public async Task<List<UndoExecutionResult>> UndoForExecutionLogAsync(long executionLogId, CancellationToken ct = default)
    {
        List<UndoableActionRecord> targets;
        lock (_sync)
        {
            PurgeExpiredLocked();
            targets = _records.Where(r => r.ExecutionLogId == executionLogId && !r.IsUndone).ToList();
        }

        var results = new List<UndoExecutionResult>();
        bool anyChanged = false;
        foreach (var item in targets)
        {
            var res = await ExecuteUndoRecordAsync(item, ct).ConfigureAwait(false);
            if (res.Success)
            {
                item.IsUndone = true;
                anyChanged = true;
            }
            results.Add(res);
        }

        if (anyChanged)
        {
            UndoHistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        return results;
    }

    private async Task<UndoExecutionResult> ExecuteUndoRecordAsync(UndoableActionRecord record, CancellationToken ct)
    {
        try
        {
            switch (record.CommandType)
            {
                case UndoCommandType.ReopenProcess:
                {
                    record.Payload.TryGetValue("executablePath", out var exePath);
                    record.Payload.TryGetValue("processName", out var procName);
                    if (string.IsNullOrWhiteSpace(exePath))
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NoExePath"), record);
                    }

                    var check = _securityGuard.ValidateExecutablePath(exePath);
                    if (!check.IsValid)
                    {
                        return new UndoExecutionResult(false, check.ErrorMessage ?? "Invalid path", record);
                    }

                    var psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        UseShellExecute = true
                    };
                    Process.Start(psi);
                    var msg = LocalizationManager.Format("Undo_ReopenedApp", procName ?? exePath);
                    _logger.Info(nameof(UndoService), msg);
                    return new UndoExecutionResult(true, msg, record);
                }

                case UndoCommandType.RestoreWindowState:
                {
                    if (!record.Payload.TryGetValue("hwnd", out var hwndStr) ||
                        !long.TryParse(hwndStr, out long hwndVal) ||
                        hwndVal == 0)
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_WindowMissing"), record);
                    }

                    record.Payload.TryGetValue("revertAction", out var revertAction);
                    record.Payload.TryGetValue("label", out var label);
                    nint hwnd = new nint(hwndVal);
                    bool ok = string.Equals(revertAction, "Minimize", StringComparison.OrdinalIgnoreCase)
                        ? _windowControlService.MinimizeWindow(hwnd)
                        : _windowControlService.RestoreWindow(hwnd) && _windowControlService.FocusWindow(hwnd);

                    var msg = ok
                        ? LocalizationManager.Format("Undo_RestoredWindow", label ?? hwndStr)
                        : LocalizationManager.Get("Undo_WindowMissing");
                    return new UndoExecutionResult(ok, msg, record);
                }

                case UndoCommandType.RestoreClipboard:
                {
                    record.Payload.TryGetValue("previousText", out var prevText);
                    bool ok = _clipboardService.TrySetText(prevText ?? string.Empty);
                    var msg = ok
                        ? LocalizationManager.Get("Undo_RestoredClipboard")
                        : LocalizationManager.Get("Undo_ClipboardFailed");
                    return new UndoExecutionResult(ok, msg, record);
                }

                case UndoCommandType.RestoreVariable:
                {
                    if (!record.Payload.TryGetValue("key", out var key) || string.IsNullOrWhiteSpace(key))
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NotAvailable"), record);
                    }

                    var scope = record.Payload.TryGetValue("scope", out var scopeStr) &&
                                Enum.TryParse<VariableScope>(scopeStr, out var parsedScope)
                        ? parsedScope
                        : VariableScope.Global;

                    var dataType = record.Payload.TryGetValue("dataType", out var dtStr) &&
                                   Enum.TryParse<VariableDataType>(dtStr, out var parsedType)
                        ? parsedType
                        : VariableDataType.Text;

                    bool existed = record.Payload.TryGetValue("existed", out var existedStr) &&
                                   string.Equals(existedStr, "true", StringComparison.OrdinalIgnoreCase);

                    if (!existed)
                    {
                        var compKey = AutomationVariable.BuildCompositeId(scope, record.RuleId, key);
                        await _variableService.DeleteAsync(compKey, ct).ConfigureAwait(false);
                    }
                    else
                    {
                        record.Payload.TryGetValue("previousValue", out var prevVal);
                        await _variableService.SetAsync(
                            scope,
                            key,
                            dataType,
                            prevVal ?? string.Empty,
                            record.RuleId,
                            ct).ConfigureAwait(false);
                    }

                    var msg = LocalizationManager.Format("Undo_RestoredVariable", key);
                    return new UndoExecutionResult(true, msg, record);
                }

                case UndoCommandType.MoveFileBack:
                {
                    if (!record.Payload.TryGetValue("pairs", out var pairsRaw) || string.IsNullOrWhiteSpace(pairsRaw))
                    {
                        if (record.Payload.TryGetValue("currentPath", out var cur) &&
                            record.Payload.TryGetValue("originalPath", out var orig) &&
                            File.Exists(cur) &&
                            SecurityGuard.ValidateSafeFileOrFolderPath(cur) &&
                            SecurityGuard.ValidateSafeFileOrFolderPath(orig))
                        {
                            var dir = Path.GetDirectoryName(orig);
                            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                            File.Move(cur, orig, overwrite: false);
                            return new UndoExecutionResult(true, LocalizationManager.Format("Undo_RestoredFile", Path.GetFileName(orig)), record);
                        }
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NotAvailable"), record);
                    }

                    int restoredCount = 0;
                    foreach (var line in pairsRaw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var sep = line.Split('|', 2);
                        if (sep.Length == 2 && File.Exists(sep[0]) && !File.Exists(sep[1]) &&
                            SecurityGuard.ValidateSafeFileOrFolderPath(sep[0]) &&
                            SecurityGuard.ValidateSafeFileOrFolderPath(sep[1]))
                        {
                            var d = Path.GetDirectoryName(sep[1]);
                            if (!string.IsNullOrWhiteSpace(d)) Directory.CreateDirectory(d);
                            File.Move(sep[0], sep[1], overwrite: false);
                            restoredCount++;
                        }
                    }

                    return new UndoExecutionResult(
                        restoredCount > 0,
                        LocalizationManager.Format("Undo_RestoredFilesCount", restoredCount),
                        record);
                }

                case UndoCommandType.RestoreWindowBounds:
                {
                    if (_systemControlService is null ||
                        !record.Payload.TryGetValue("hwnd", out var hwndStr) || !long.TryParse(hwndStr, out long h) ||
                        !record.Payload.TryGetValue("left", out var lStr) || !int.TryParse(lStr, out int l) ||
                        !record.Payload.TryGetValue("top", out var tStr) || !int.TryParse(tStr, out int t) ||
                        !record.Payload.TryGetValue("width", out var wStr) || !int.TryParse(wStr, out int w) ||
                        !record.Payload.TryGetValue("height", out var htStr) || !int.TryParse(htStr, out int ht))
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_WindowMissing"), record);
                    }

                    bool ok = _systemControlService.SetWindowBounds(new nint(h), new WindowRect(l, t, w, ht));
                    return new UndoExecutionResult(ok, LocalizationManager.Format("Undo_RestoredWindow", record.Payload.GetValueOrDefault("label") ?? hwndStr), record);
                }

                case UndoCommandType.ToggleAlwaysOnTopBack:
                {
                    if (_systemControlService is null ||
                        !record.Payload.TryGetValue("hwnd", out var hwndStr) || !long.TryParse(hwndStr, out long h))
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_WindowMissing"), record);
                    }
                    bool prevTop = record.Payload.TryGetValue("previousTopmost", out var pt) && string.Equals(pt, "true", StringComparison.OrdinalIgnoreCase);
                    bool ok = _systemControlService.SetWindowAlwaysOnTop(new nint(h), prevTop);
                    return new UndoExecutionResult(ok, LocalizationManager.Format("Undo_RestoredWindow", record.Payload.GetValueOrDefault("label") ?? hwndStr), record);
                }

                case UndoCommandType.RestoreFocusAssist:
                {
                    bool prev = record.Payload.TryGetValue("previousEnabled", out var pe) && string.Equals(pe, "true", StringComparison.OrdinalIgnoreCase);
                    var updated = _settingsService.Current.Clone();
                    updated.FocusAssistEnabled = prev;
                    await _settingsService.SaveAsync(updated, ct).ConfigureAwait(false);
                    _systemControlService?.SetFocusAssist(prev);
                    return new UndoExecutionResult(true, LocalizationManager.Get("Undo_RestoredFocusAssist"), record);
                }

                case UndoCommandType.UnblockSites:
                {
                    if (_systemControlService is null || !record.Payload.TryGetValue("domains", out var doms))
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NotAvailable"), record);
                    }
                    var list = doms.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    var res = _systemControlService.SetBlockedDomains(list, NetworkBlockAction.Allow);
                    return new UndoExecutionResult(res.Success, res.Message, record);
                }

                case UndoCommandType.DisconnectVpn:
                {
                    if (_systemControlService is null || !record.Payload.TryGetValue("vpnName", out var vpn))
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NotAvailable"), record);
                    }
                    bool prevDisconnect = record.Payload.TryGetValue("wasDisconnect", out var wd) && string.Equals(wd, "true", StringComparison.OrdinalIgnoreCase);
                    var res = _systemControlService.ManageVpn(vpn, disconnect: !prevDisconnect);
                    return new UndoExecutionResult(res.Success, res.Message, record);
                }

                case UndoCommandType.SwitchProfileBack:
                {
                    if (_contextProfileService is null ||
                        !record.Payload.TryGetValue("previousProfileId", out var pidStr) ||
                        !Guid.TryParse(pidStr, out var prevPid))
                    {
                        return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NotAvailable"), record);
                    }
                    var switched = await _contextProfileService.SetActiveProfileAsync(prevPid, isAutomatic: false, reason: "Deshacer cambio de perfil", ct).ConfigureAwait(false);
                    return new UndoExecutionResult(switched is not null, LocalizationManager.Format("Undo_RestoredProfile", switched?.Name ?? pidStr), record);
                }

                default:
                    return new UndoExecutionResult(false, LocalizationManager.Get("Undo_NotAvailable"), record);
            }
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(UndoService), $"Error al deshacer acción '{record.Description}': {ex.Message}");
            return new UndoExecutionResult(false, ex.Message, record);
        }
    }

    private bool PurgeExpiredLocked()
    {
        var now = DateTime.UtcNow;
        int removed = _records.RemoveAll(r => r.ExpiresAtUtc < now);
        return removed > 0;
    }
}
