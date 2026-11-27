using ChronoRule.Core.Models;

namespace ChronoRule.Core.Automation;

public enum RuleComponentCategory
{
    TimeAndSchedule = 0,
    ApplicationAndWindows = 1,
    ActivityAndIdle = 2,
    SystemAndHardware = 3,
    FilesAndNetwork = 4,
    CommunicationAndNotes = 5,
    FlowControl = 6
}

public sealed record TriggerDescriptor(
    TriggerType Type,
    RuleComponentCategory Category,
    bool RequiresProcess = false,
    bool SupportsTabFilter = false,
    bool IsEventDriven = true);

public sealed record ConditionDescriptor(
    ConditionType Type,
    RuleComponentCategory Category,
    bool SupportsTabFilter = false,
    bool SupportsNegation = true);

public sealed record ActionDescriptor(
    ActionType Type,
    RuleComponentCategory Category,
    ConfirmationRiskLevel BaseRiskLevel = ConfirmationRiskLevel.Normal,
    bool SupportsVariables = true,
    bool IsReversible = false);

public interface IAutomationRegistry
{
    IReadOnlyCollection<TriggerDescriptor> GetTriggers();
    IReadOnlyCollection<ConditionDescriptor> GetConditions();
    IReadOnlyCollection<ActionDescriptor> GetActions();

    TriggerDescriptor? FindTrigger(TriggerType type);
    ConditionDescriptor? FindCondition(ConditionType type);
    ActionDescriptor? FindAction(ActionType type);

    void RegisterTrigger(TriggerDescriptor descriptor);
    void RegisterCondition(ConditionDescriptor descriptor);
    void RegisterAction(ActionDescriptor descriptor);
}

/// <summary>
/// Modular registry of rule triggers, conditions, and actions so future versions (flows, 40+ actions,
/// hardware/system triggers, and plugins) can plug in without modifying the core orchestration contract.
/// </summary>
public sealed class AutomationRegistry : IAutomationRegistry
{
    private readonly Dictionary<TriggerType, TriggerDescriptor> _triggers = new();
    private readonly Dictionary<ConditionType, ConditionDescriptor> _conditions = new();
    private readonly Dictionary<ActionType, ActionDescriptor> _actions = new();

    public AutomationRegistry()
    {
        RegisterBuiltInDescriptors();
    }

    public IReadOnlyCollection<TriggerDescriptor> GetTriggers() => _triggers.Values.ToList();
    public IReadOnlyCollection<ConditionDescriptor> GetConditions() => _conditions.Values.ToList();
    public IReadOnlyCollection<ActionDescriptor> GetActions() => _actions.Values.ToList();

    public TriggerDescriptor? FindTrigger(TriggerType type) => _triggers.GetValueOrDefault(type);
    public ConditionDescriptor? FindCondition(ConditionType type) => _conditions.GetValueOrDefault(type);
    public ActionDescriptor? FindAction(ActionType type) => _actions.GetValueOrDefault(type);

    public void RegisterTrigger(TriggerDescriptor descriptor) => _triggers[descriptor.Type] = descriptor;
    public void RegisterCondition(ConditionDescriptor descriptor) => _conditions[descriptor.Type] = descriptor;
    public void RegisterAction(ActionDescriptor descriptor) => _actions[descriptor.Type] = descriptor;

    private void RegisterBuiltInDescriptors()
    {
        // Triggers
        RegisterTrigger(new TriggerDescriptor(TriggerType.Schedule, RuleComponentCategory.TimeAndSchedule, IsEventDriven: false));
        RegisterTrigger(new TriggerDescriptor(TriggerType.PeriodicInterval, RuleComponentCategory.TimeAndSchedule, IsEventDriven: false));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ApplicationStarted, RuleComponentCategory.ApplicationAndWindows, RequiresProcess: true));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ApplicationClosed, RuleComponentCategory.ApplicationAndWindows, RequiresProcess: true));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ApplicationFocused, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterTrigger(new TriggerDescriptor(TriggerType.TabFocused, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterTrigger(new TriggerDescriptor(TriggerType.WindowTitleChanged, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterTrigger(new TriggerDescriptor(TriggerType.WindowTitleClosed, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterTrigger(new TriggerDescriptor(TriggerType.IdleTimeReached, RuleComponentCategory.ActivityAndIdle, IsEventDriven: false));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ActivityResumed, RuleComponentCategory.ActivityAndIdle));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ContinuousActivityReached, RuleComponentCategory.ActivityAndIdle));
        RegisterTrigger(new TriggerDescriptor(TriggerType.DailyActiveReached, RuleComponentCategory.ActivityAndIdle, IsEventDriven: false));
        RegisterTrigger(new TriggerDescriptor(TriggerType.SystemStartup, RuleComponentCategory.SystemAndHardware));
        RegisterTrigger(new TriggerDescriptor(TriggerType.WifiChanged, RuleComponentCategory.FilesAndNetwork));
        RegisterTrigger(new TriggerDescriptor(TriggerType.BatteryLowOrPowerChanged, RuleComponentCategory.SystemAndHardware));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ExternalMonitorChanged, RuleComponentCategory.SystemAndHardware));
        RegisterTrigger(new TriggerDescriptor(TriggerType.AudioDeviceChanged, RuleComponentCategory.SystemAndHardware));
        RegisterTrigger(new TriggerDescriptor(TriggerType.SessionLockChanged, RuleComponentCategory.SystemAndHardware));
        RegisterTrigger(new TriggerDescriptor(TriggerType.UsbDriveInserted, RuleComponentCategory.SystemAndHardware));
        RegisterTrigger(new TriggerDescriptor(TriggerType.WatchedFolderFileCreated, RuleComponentCategory.FilesAndNetwork));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ClipboardChanged, RuleComponentCategory.CommunicationAndNotes));
        RegisterTrigger(new TriggerDescriptor(TriggerType.CameraOrMicActiveChanged, RuleComponentCategory.SystemAndHardware));
        RegisterTrigger(new TriggerDescriptor(TriggerType.ContextProfileChanged, RuleComponentCategory.FlowControl));
        RegisterTrigger(new TriggerDescriptor(TriggerType.PluginEvent, RuleComponentCategory.FlowControl));

        // Conditions
        RegisterCondition(new ConditionDescriptor(ConditionType.TimeRange, RuleComponentCategory.TimeAndSchedule));
        RegisterCondition(new ConditionDescriptor(ConditionType.DaysOfWeek, RuleComponentCategory.TimeAndSchedule));
        RegisterCondition(new ConditionDescriptor(ConditionType.ApplicationRunning, RuleComponentCategory.ApplicationAndWindows));
        RegisterCondition(new ConditionDescriptor(ConditionType.AnyProcessRunning, RuleComponentCategory.ApplicationAndWindows));
        RegisterCondition(new ConditionDescriptor(ConditionType.ApplicationFocused, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterCondition(new ConditionDescriptor(ConditionType.WindowTitleMatches, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterCondition(new ConditionDescriptor(ConditionType.TabUniqueIdActive, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterCondition(new ConditionDescriptor(ConditionType.TabOpenAnywhere, RuleComponentCategory.ApplicationAndWindows, SupportsTabFilter: true));
        RegisterCondition(new ConditionDescriptor(ConditionType.IdleState, RuleComponentCategory.ActivityAndIdle));
        RegisterCondition(new ConditionDescriptor(ConditionType.ContinuousActivityMinutes, RuleComponentCategory.ActivityAndIdle));
        RegisterCondition(new ConditionDescriptor(ConditionType.DailyActiveMinutes, RuleComponentCategory.ActivityAndIdle));
        RegisterCondition(new ConditionDescriptor(ConditionType.RuleEnabled, RuleComponentCategory.FlowControl));
        RegisterCondition(new ConditionDescriptor(ConditionType.VariableMatches, RuleComponentCategory.FlowControl));
        RegisterCondition(new ConditionDescriptor(ConditionType.LastStepSucceeded, RuleComponentCategory.FlowControl));
        RegisterCondition(new ConditionDescriptor(ConditionType.ContextProfileActive, RuleComponentCategory.FlowControl));
        RegisterCondition(new ConditionDescriptor(ConditionType.WifiSsidMatches, RuleComponentCategory.FilesAndNetwork));
        RegisterCondition(new ConditionDescriptor(ConditionType.BatteryOrPowerState, RuleComponentCategory.SystemAndHardware));
        RegisterCondition(new ConditionDescriptor(ConditionType.CameraOrMicActive, RuleComponentCategory.SystemAndHardware));
        RegisterCondition(new ConditionDescriptor(ConditionType.PluginCondition, RuleComponentCategory.FlowControl));

        // Actions
        RegisterAction(new ActionDescriptor(ActionType.OpenApplication, RuleComponentCategory.ApplicationAndWindows));
        RegisterAction(new ActionDescriptor(ActionType.CloseApplication, RuleComponentCategory.ApplicationAndWindows, ConfirmationRiskLevel.Destructive, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.FocusWindow, RuleComponentCategory.ApplicationAndWindows, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.MinimizeWindow, RuleComponentCategory.ApplicationAndWindows, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.MaximizeWindow, RuleComponentCategory.ApplicationAndWindows, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.CloseWindowByTitle, RuleComponentCategory.ApplicationAndWindows, ConfirmationRiskLevel.Elevated));
        RegisterAction(new ActionDescriptor(ActionType.OpenFolder, RuleComponentCategory.FilesAndNetwork));
        RegisterAction(new ActionDescriptor(ActionType.OpenUrl, RuleComponentCategory.FilesAndNetwork));
        RegisterAction(new ActionDescriptor(ActionType.ShowNotification, RuleComponentCategory.CommunicationAndNotes));
        RegisterAction(new ActionDescriptor(ActionType.CopyToClipboard, RuleComponentCategory.CommunicationAndNotes, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.WriteNoteToFile, RuleComponentCategory.CommunicationAndNotes));
        RegisterAction(new ActionDescriptor(ActionType.PlaySystemSound, RuleComponentCategory.SystemAndHardware, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.WaitDelay, RuleComponentCategory.FlowControl, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.TriggerRule, RuleComponentCategory.FlowControl, ConfirmationRiskLevel.Elevated));
        RegisterAction(new ActionDescriptor(ActionType.CustomCommand, RuleComponentCategory.SystemAndHardware, ConfirmationRiskLevel.Destructive));
        RegisterAction(new ActionDescriptor(ActionType.SetVariable, RuleComponentCategory.FlowControl, SupportsVariables: true, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.IncrementCounter, RuleComponentCategory.FlowControl, SupportsVariables: true, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.ResetDailyState, RuleComponentCategory.FlowControl, ConfirmationRiskLevel.Elevated, SupportsVariables: false));
        // Part 3 System (7)
        RegisterAction(new ActionDescriptor(ActionType.SetSystemVolume, RuleComponentCategory.SystemAndHardware, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.SetScreenBrightness, RuleComponentCategory.SystemAndHardware, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.LockWorkstation, RuleComponentCategory.SystemAndHardware, ConfirmationRiskLevel.Elevated, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.SuspendSystem, RuleComponentCategory.SystemAndHardware, ConfirmationRiskLevel.Destructive, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.SetPowerPlan, RuleComponentCategory.SystemAndHardware, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.SetFocusAssistMode, RuleComponentCategory.SystemAndHardware, SupportsVariables: false, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.SwitchVirtualDesktop, RuleComponentCategory.SystemAndHardware, SupportsVariables: false));
        // Part 3 Windows Layout (4)
        RegisterAction(new ActionDescriptor(ActionType.ArrangeWindowsGrid, RuleComponentCategory.ApplicationAndWindows, SupportsVariables: false));
        RegisterAction(new ActionDescriptor(ActionType.MoveWindowToMonitor, RuleComponentCategory.ApplicationAndWindows, SupportsVariables: false, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.ToggleWindowAlwaysOnTop, RuleComponentCategory.ApplicationAndWindows, SupportsVariables: false, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.ResizeWindowByProfile, RuleComponentCategory.ApplicationAndWindows, SupportsVariables: false, IsReversible: true));
        // Part 3 Files (6)
        RegisterAction(new ActionDescriptor(ActionType.MoveFile, RuleComponentCategory.FilesAndNetwork, ConfirmationRiskLevel.Elevated, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.CopyFile, RuleComponentCategory.FilesAndNetwork));
        RegisterAction(new ActionDescriptor(ActionType.RenameFile, RuleComponentCategory.FilesAndNetwork, ConfirmationRiskLevel.Elevated, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.OrganizeFolderByRules, RuleComponentCategory.FilesAndNetwork, ConfirmationRiskLevel.Elevated, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.CreateDailyFolder, RuleComponentCategory.FilesAndNetwork));
        RegisterAction(new ActionDescriptor(ActionType.CleanTempFiles, RuleComponentCategory.FilesAndNetwork, ConfirmationRiskLevel.Destructive));
        // Part 3 Network (2)
        RegisterAction(new ActionDescriptor(ActionType.ManageVpnConnection, RuleComponentCategory.FilesAndNetwork, ConfirmationRiskLevel.Elevated, IsReversible: true));
        RegisterAction(new ActionDescriptor(ActionType.BlockSiteTemporarily, RuleComponentCategory.FilesAndNetwork, ConfirmationRiskLevel.Elevated, IsReversible: true));
        // Part 3 Communication (3)
        RegisterAction(new ActionDescriptor(ActionType.SendWebhook, RuleComponentCategory.CommunicationAndNotes));
        RegisterAction(new ActionDescriptor(ActionType.SendEmailSummary, RuleComponentCategory.CommunicationAndNotes));
        RegisterAction(new ActionDescriptor(ActionType.WriteCalendarEvent, RuleComponentCategory.CommunicationAndNotes));
        // Part 3 Text & Captures (3)
        RegisterAction(new ActionDescriptor(ActionType.CaptureWindowScreenshot, RuleComponentCategory.CommunicationAndNotes));
        RegisterAction(new ActionDescriptor(ActionType.WriteDailyJournalTemplate, RuleComponentCategory.CommunicationAndNotes));
        RegisterAction(new ActionDescriptor(ActionType.CopyDailyStatsToClipboard, RuleComponentCategory.CommunicationAndNotes, IsReversible: true));
        // Part 3 Context Profile (1)
        RegisterAction(new ActionDescriptor(ActionType.SwitchContextProfile, RuleComponentCategory.FlowControl, IsReversible: true));
        // Part 4 Plugins (1)
        RegisterAction(new ActionDescriptor(ActionType.PluginAction, RuleComponentCategory.FlowControl, ConfirmationRiskLevel.Elevated, SupportsVariables: true));
    }
}
