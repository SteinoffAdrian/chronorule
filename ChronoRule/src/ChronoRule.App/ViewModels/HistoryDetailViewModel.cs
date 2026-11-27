using System.Windows.Input;
using ChronoRule.App.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;

namespace ChronoRule.App.ViewModels;

public sealed record DetailFieldItem(string Label, string Value);

public sealed class HistoryDetailViewModel : ObservableObject
{
    private readonly IClipboardService _clipboardService;
    private readonly IUndoService? _undoService;
    private readonly long _executionLogId;
    private string _copiedFeedback = string.Empty;
    private bool _canUndo;

    public string HeaderTitle { get; }
    public string ProcessName { get; }
    public string ApplicationName { get; }
    public string WindowTitle { get; }
    public string UniqueTabId { get; }
    public bool HasWindowTitle => !string.IsNullOrWhiteSpace(WindowTitle);
    public IReadOnlyList<DetailFieldItem> Fields { get; }
    public IReadOnlyList<ConditionTraceEntry> ConditionTrace { get; }
    public IReadOnlyList<ExecutionTraceStep> ExecutionTrace { get; }
    public bool HasConditionTrace => ConditionTrace.Count > 0;
    public bool HasExecutionTrace => ExecutionTrace.Count > 0;

    public bool CanUndo
    {
        get => _canUndo;
        private set => SetProperty(ref _canUndo, value);
    }

    public string WindowTitleDisplay => HasWindowTitle
        ? WindowTitle
        : LocalizationManager.Get("Det_NoTitleRecorded");

    public string CopiedFeedback
    {
        get => _copiedFeedback;
        private set => SetProperty(ref _copiedFeedback, value);
    }

    public AutomationRule? PendingRuleDraft { get; private set; }

    public event EventHandler? CloseRequested;

    public ICommand CopyTabIdCommand { get; }
    public ICommand UseAsTriggerCommand { get; }
    public ICommand UseAsConditionCommand { get; }
    public ICommand UseAsActionCommand { get; }
    public ICommand UndoLogActionsCommand { get; }
    public ICommand CloseCommand { get; }

    private HistoryDetailViewModel(
        string headerTitle,
        string processName,
        string applicationName,
        string windowTitle,
        string uniqueTabId,
        IReadOnlyList<DetailFieldItem> fields,
        IClipboardService clipboardService,
        IReadOnlyList<ConditionTraceEntry>? conditionTrace = null,
        IReadOnlyList<ExecutionTraceStep>? executionTrace = null,
        IUndoService? undoService = null,
        long executionLogId = 0,
        bool canUndo = false)
    {
        HeaderTitle = headerTitle;
        ProcessName = processName;
        ApplicationName = applicationName;
        WindowTitle = windowTitle;
        UniqueTabId = uniqueTabId;
        Fields = fields;
        ConditionTrace = conditionTrace ?? Array.Empty<ConditionTraceEntry>();
        ExecutionTrace = executionTrace ?? Array.Empty<ExecutionTraceStep>();
        _clipboardService = clipboardService;
        _undoService = undoService;
        _executionLogId = executionLogId;
        _canUndo = canUndo;

        CopyTabIdCommand = new RelayCommand(CopyUniqueId);
        UseAsTriggerCommand = new RelayCommand(() => RequestRuleDraft("trigger"));
        UseAsConditionCommand = new RelayCommand(() => RequestRuleDraft("condition"));
        UseAsActionCommand = new RelayCommand(() => RequestRuleDraft("action"));
        UndoLogActionsCommand = new AsyncRelayCommand(UndoLogActionsAsync);
        CloseCommand = new RelayCommand(() => CloseRequested?.Invoke(this, EventArgs.Empty));
    }

    public static HistoryDetailViewModel FromSession(ActivitySession session, IClipboardService? clipboardService = null)
    {
        clipboardService ??= new WpfClipboardService();
        var title = session.WindowTitle ?? string.Empty;
        var tabId = session.ResolvedTabIdentifier;
        var duration = TimeSpan.FromSeconds(Math.Max(0, session.DurationSeconds));
        var durationText = duration.TotalHours >= 1
            ? $"{(int)duration.TotalHours}h {duration.Minutes:D2}m {duration.Seconds:D2}s"
            : $"{duration.Minutes}m {duration.Seconds:D2}s";

        var fields = new List<DetailFieldItem>
        {
            new(LocalizationManager.Get("Det_LblApp"), session.ApplicationName),
            new(LocalizationManager.Get("Det_LblProcess"), session.ProcessName),
            new(LocalizationManager.Get("Det_LblCategory"), session.CategoryName),
            new(LocalizationManager.Get("Det_LblStart"), session.StartTimeLocal.ToString("dd/MM/yyyy HH:mm:ss")),
            new(LocalizationManager.Get("Det_LblEnd"), session.EndTimeLocal.ToString("dd/MM/yyyy HH:mm:ss")),
            new(LocalizationManager.Get("Det_LblDuration"), durationText),
            new(LocalizationManager.Get("Det_LblState"), LocalizationManager.GetEnumLabel(session.State)),
            new(LocalizationManager.Get("Det_LblExePath"), string.IsNullOrWhiteSpace(session.ExecutablePath) ? "—" : session.ExecutablePath)
        };

        return new HistoryDetailViewModel(
            LocalizationManager.Get("Det_HeaderSession"),
            session.ProcessName,
            session.ApplicationName,
            title,
            tabId,
            fields,
            clipboardService);
    }

    public static HistoryDetailViewModel FromExecutionLog(
        RuleExecutionLog log,
        IClipboardService? clipboardService = null,
        IUndoService? undoService = null)
    {
        clipboardService ??= new WpfClipboardService();
        var title = log.ContextWindowTitle ?? string.Empty;
        var proc = string.IsNullOrWhiteSpace(log.ContextProcessName) ? log.TriggerSource : log.ContextProcessName;
        var tabId = !string.IsNullOrWhiteSpace(log.ResolvedContextTabId)
            ? log.ResolvedContextTabId
            : TabIdentityService.ComputeTabUniqueId(proc, title);

        var fields = new List<DetailFieldItem>
        {
            new(LocalizationManager.Get("Det_LblRule"), log.RuleName),
            new(LocalizationManager.Get("Det_LblTriggerSource"), log.TriggerSource),
            new(LocalizationManager.Get("Det_LblStatus"), LocalizationManager.GetEnumLabel(log.Status)),
            new(LocalizationManager.Get("Det_LblStart"), log.ExecutedAtLocal.ToString("dd/MM/yyyy HH:mm:ss")),
            new(LocalizationManager.Get("Det_LblDuration"), $"{log.DurationMs} ms"),
            new(LocalizationManager.Get("Det_LblActionPerformed"), string.IsNullOrWhiteSpace(log.ActionPerformed) ? "—" : log.ActionPerformed),
            new(LocalizationManager.Get("Det_LblResultMessage"), string.IsNullOrWhiteSpace(log.ResultMessage) ? "—" : log.ResultMessage)
        };

        bool canUndo = undoService is not null &&
                       undoService.GetAvailableUndoActions().Any(u => u.ExecutionLogId == log.Id);

        return new HistoryDetailViewModel(
            LocalizationManager.Get("Det_HeaderExecution"),
            proc,
            log.RuleName,
            title,
            tabId,
            fields,
            clipboardService,
            log.ConditionTrace,
            log.ExecutionTrace,
            undoService,
            log.Id,
            canUndo);
    }

    public static AutomationRule BuildRuleDraft(
        string mode,
        string processName,
        string applicationName,
        string windowTitle,
        string uniqueTabId)
    {
        var label = string.IsNullOrWhiteSpace(windowTitle)
            ? (string.IsNullOrWhiteSpace(applicationName) ? processName : applicationName)
            : TabIdentityService.NormalizeTabTitle(windowTitle);

        if (label.Length > 42)
        {
            label = label[..42] + "...";
        }

        var rule = new AutomationRule
        {
            Name = $"Regla · {label}",
            Description = $"Generada desde historial ({uniqueTabId})",
            IsEnabled = true,
            CooldownSeconds = 30
        };

        var hasTitle = !string.IsNullOrWhiteSpace(windowTitle);

        switch (mode.ToLowerInvariant())
        {
            case "condition":
                rule.Trigger = new TriggerConfig
                {
                    Type = TriggerType.ApplicationFocused,
                    TargetProcessName = processName
                };
                rule.Conditions.Add(new ConditionConfig
                {
                    Type = hasTitle ? ConditionType.TabUniqueIdActive : ConditionType.ApplicationFocused,
                    TargetProcessName = processName,
                    TargetWindowTitle = TabIdentityService.NormalizeTabTitle(windowTitle),
                    TargetTabId = uniqueTabId,
                    TitleMatchMode = hasTitle ? TitleMatchMode.TabId : TitleMatchMode.Contains
                });
                rule.Actions.Add(new ActionConfig
                {
                    Type = ActionType.ShowNotification,
                    NotificationTitle = $"Condición activa: {label}",
                    NotificationMessage = "Detectado {app} — {tab} ({tab_id})"
                });
                break;

            case "action":
                rule.Trigger = new TriggerConfig
                {
                    Type = TriggerType.IdleTimeReached,
                    ThresholdMinutes = 10
                };
                rule.Actions.Add(new ActionConfig
                {
                    Type = ActionType.FocusWindow,
                    ExecutablePathOrProcess = processName,
                    TargetWindowTitle = TabIdentityService.NormalizeTabTitle(windowTitle),
                    TargetTabId = uniqueTabId,
                    TitleMatchMode = hasTitle ? TitleMatchMode.TabId : TitleMatchMode.Contains
                });
                break;

            default:
                rule.Trigger = new TriggerConfig
                {
                    Type = hasTitle ? TriggerType.TabFocused : TriggerType.ApplicationFocused,
                    TargetProcessName = processName,
                    TargetWindowTitle = TabIdentityService.NormalizeTabTitle(windowTitle),
                    TargetTabId = uniqueTabId,
                    TitleMatchMode = hasTitle ? TitleMatchMode.TabId : TitleMatchMode.Contains
                };
                rule.Actions.Add(new ActionConfig
                {
                    Type = ActionType.ShowNotification,
                    NotificationTitle = $"Pestaña detectada: {label}",
                    NotificationMessage = "Activo: {tab} | ID: {tab_id}"
                });
                break;
        }

        return rule;
    }

    private async Task UndoLogActionsAsync()
    {
        if (_undoService is null || _executionLogId <= 0) return;

        var results = await _undoService.UndoForExecutionLogAsync(_executionLogId);
        CopiedFeedback = results.Count > 0
            ? string.Join(" | ", results.Select(r => r.Message))
            : LocalizationManager.Get("Undo_NotAvailable");
        CanUndo = _undoService.GetAvailableUndoActions().Any(u => u.ExecutionLogId == _executionLogId);
    }

    private void CopyUniqueId()
    {
        try
        {
            _clipboardService.SetText(UniqueTabId);
            CopiedFeedback = LocalizationManager.Get("Det_CopiedFeedback");
        }
        catch
        {
        }
    }

    private void RequestRuleDraft(string mode)
    {
        PendingRuleDraft = BuildRuleDraft(mode, ProcessName, ApplicationName, WindowTitle, UniqueTabId);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
