using System.Text.Json.Serialization;
using ChronoRule.Core.Localization;

namespace ChronoRule.Core.Models;

public sealed class ActionConfig
{
    public int Order { get; set; }
    public ActionType Type { get; set; }

    public string ExecutablePathOrProcess { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public bool AllowForceKillOnTimeout { get; set; }
    public string FolderPath { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string NotificationTitle { get; set; } = string.Empty;
    public string NotificationMessage { get; set; } = string.Empty;
    public int DelaySeconds { get; set; } = 5;
    public string CommandText { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public bool RequireConfirmation { get; set; } = true;

    public string TargetWindowTitle { get; set; } = string.Empty;
    public string TargetTabId { get; set; } = string.Empty;
    public TitleMatchMode TitleMatchMode { get; set; } = TitleMatchMode.Contains;
    public string ClipboardText { get; set; } = string.Empty;
    public string NoteFileName { get; set; } = "bitacora.txt";
    public string NoteContent { get; set; } = string.Empty;
    public Guid? TargetRuleId { get; set; }
    public string TargetRuleName { get; set; } = string.Empty;

    // v4 Part 2: Variable actions & named step outputs
    public string StepId { get; set; } = string.Empty;
    public string VariableKey { get; set; } = string.Empty;
    public VariableScope VariableScope { get; set; } = VariableScope.Global;
    public VariableDataType VariableDataType { get; set; } = VariableDataType.Text;
    public VariableOperation VariableOperation { get; set; } = VariableOperation.Set;
    public string VariableValue { get; set; } = string.Empty;

    // v4 Part 3: System, Window Layout, Files, Network, Comms, Captures & Context Profiles
    public int VolumePercent { get; set; } = 50;
    public bool VolumeMute { get; set; }
    public int BrightnessPercent { get; set; } = 75;
    public PowerPlanMode PowerPlan { get; set; } = PowerPlanMode.Balanced;
    public bool FocusAssistEnable { get; set; } = true;
    public VirtualDesktopDirection DesktopDirection { get; set; } = VirtualDesktopDirection.Next;

    public WindowLayoutPreset WindowLayout { get; set; } = WindowLayoutPreset.LeftHalf;
    public int TargetMonitorIndex { get; set; } = 2;
    public bool AlwaysOnTopEnable { get; set; } = true;

    public string SourceFilePath { get; set; } = string.Empty;
    public string DestinationPath { get; set; } = string.Empty;
    public string RenamePattern { get; set; } = string.Empty;
    public int CleanMaxAgeHours { get; set; } = 24;

    public string VpnName { get; set; } = string.Empty;
    public bool VpnDisconnect { get; set; }
    public string BlockedDomains { get; set; } = string.Empty;
    public int BlockDurationMinutes { get; set; } = 30;
    public NetworkBlockAction NetworkBlockAction { get; set; } = NetworkBlockAction.Block;

    public string WebhookUrl { get; set; } = string.Empty;
    public string WebhookPayloadTemplate { get; set; } = "{\"rule\":\"{rule}\",\"app\":\"{app}\",\"activeMin\":{active_min}}";
    public string EmailRecipient { get; set; } = string.Empty;
    public string EmailSubject { get; set; } = "Resumen ChronoRule ({date})";
    public string EmailBodyTemplate { get; set; } = "Perfil: {profile}\nMinutos activos: {active_min}\nÚltima app: {app}";
    public string CalendarEventTitle { get; set; } = string.Empty;
    public int CalendarDurationMinutes { get; set; } = 30;

    public Guid? TargetContextProfileId { get; set; }
    public string TargetContextProfileName { get; set; } = string.Empty;

    // v4 Part 4: Plugin Action extension fields
    public string PluginId { get; set; } = string.Empty;
    public string PluginComponentId { get; set; } = string.Empty;
    public Dictionary<string, string> PluginParameters { get; set; } = new();

    [JsonIgnore]
    public string Summary
    {
        get
        {
            var winTarget = !string.IsNullOrWhiteSpace(TargetTabId)
                ? $"[{TargetTabId}]"
                : (!string.IsNullOrWhiteSpace(TargetWindowTitle) ? $"\"{TargetWindowTitle}\"" : ExecutablePathOrProcess);

            return Type switch
            {
                ActionType.OpenApplication => LocalizationManager.Format("Sum_Act_OpenApp", $"{ExecutablePathOrProcess}{(string.IsNullOrWhiteSpace(Arguments) ? string.Empty : $" {Arguments}")}"),
                ActionType.CloseApplication => LocalizationManager.Format("Sum_Act_CloseApp", ExecutablePathOrProcess),
                ActionType.OpenFolder => LocalizationManager.Format("Sum_Act_OpenFolder", FolderPath),
                ActionType.OpenUrl => LocalizationManager.Format("Sum_Act_OpenUrl", Url),
                ActionType.ShowNotification => LocalizationManager.Format("Sum_Act_ShowNotif", NotificationTitle),
                ActionType.WaitDelay => LocalizationManager.Format("Sum_Act_WaitDelay", DelaySeconds),
                ActionType.CustomCommand => LocalizationManager.Format("Sum_Act_CustomCmd", CommandText),
                ActionType.FocusWindow => LocalizationManager.Format("ActSum_FocusWin", winTarget),
                ActionType.MinimizeWindow => LocalizationManager.Format("ActSum_MinimizeWin", winTarget),
                ActionType.MaximizeWindow => LocalizationManager.Format("ActSum_MaximizeWin", winTarget),
                ActionType.CloseWindowByTitle => LocalizationManager.Format("ActSum_CloseWin", winTarget),
                ActionType.CopyToClipboard => LocalizationManager.Format("ActSum_Clipboard", Truncate(ClipboardText, 40)),
                ActionType.WriteNoteToFile => LocalizationManager.Format("ActSum_WriteNote", NoteFileName, Truncate(NoteContent, 30)),
                ActionType.PlaySystemSound => LocalizationManager.Get("ActSum_PlaySound"),
                ActionType.TriggerRule => LocalizationManager.Format("ActSum_TriggerRule", string.IsNullOrWhiteSpace(TargetRuleName) ? TargetRuleId?.ToString() ?? "?" : TargetRuleName),
                ActionType.SetVariable => LocalizationManager.Format(
                    "ActSum_SetVar",
                    LocalizationManager.GetEnumLabel(VariableScope),
                    VariableKey,
                    LocalizationManager.GetEnumLabel(VariableOperation),
                    Truncate(VariableValue, 28)),
                ActionType.IncrementCounter => LocalizationManager.Format(
                    "ActSum_IncCounter",
                    LocalizationManager.GetEnumLabel(VariableScope),
                    VariableKey,
                    string.IsNullOrWhiteSpace(VariableValue) ? "1" : VariableValue),
                ActionType.ResetDailyState => LocalizationManager.Get("ActSum_ResetDaily"),

                ActionType.SetSystemVolume => VolumeMute
                    ? LocalizationManager.Get("ActSum_MuteVolume")
                    : LocalizationManager.Format("ActSum_SetVolume", VolumePercent),
                ActionType.SetScreenBrightness => LocalizationManager.Format("ActSum_SetBrightness", BrightnessPercent),
                ActionType.LockWorkstation => LocalizationManager.Get("ActSum_LockPc"),
                ActionType.SuspendSystem => LocalizationManager.Get("ActSum_SuspendPc"),
                ActionType.SetPowerPlan => LocalizationManager.Format("ActSum_PowerPlan", LocalizationManager.GetEnumLabel(PowerPlan)),
                ActionType.SetFocusAssistMode => LocalizationManager.Format("ActSum_FocusAssist", FocusAssistEnable ? "ON" : "OFF"),
                ActionType.SwitchVirtualDesktop => LocalizationManager.Format("ActSum_VirtualDesktop", LocalizationManager.GetEnumLabel(DesktopDirection)),
                ActionType.ArrangeWindowsGrid => LocalizationManager.Get("ActSum_ArrangeGrid"),
                ActionType.MoveWindowToMonitor => LocalizationManager.Format("ActSum_MoveMonitor", TargetMonitorIndex, winTarget),
                ActionType.ToggleWindowAlwaysOnTop => LocalizationManager.Format("ActSum_AlwaysOnTop", winTarget),
                ActionType.ResizeWindowByProfile => LocalizationManager.Format("ActSum_ResizeProfile", LocalizationManager.GetEnumLabel(WindowLayout)),
                ActionType.MoveFile => LocalizationManager.Format("ActSum_MoveFile", Truncate(SourceFilePath, 26), Truncate(DestinationPath, 26)),
                ActionType.CopyFile => LocalizationManager.Format("ActSum_CopyFile", Truncate(SourceFilePath, 26), Truncate(DestinationPath, 26)),
                ActionType.RenameFile => LocalizationManager.Format("ActSum_RenameFile", Truncate(SourceFilePath, 24), RenamePattern),
                ActionType.OrganizeFolderByRules => LocalizationManager.Format("ActSum_OrganizeFolder", Truncate(FolderPath, 32)),
                ActionType.CreateDailyFolder => LocalizationManager.Format("ActSum_DailyFolder", Truncate(FolderPath, 32)),
                ActionType.CleanTempFiles => LocalizationManager.Format("ActSum_CleanTemp", CleanMaxAgeHours),
                ActionType.ManageVpnConnection => VpnDisconnect
                    ? LocalizationManager.Format("ActSum_VpnDisconnect", VpnName)
                    : LocalizationManager.Format("ActSum_VpnConnect", VpnName),
                ActionType.BlockSiteTemporarily => LocalizationManager.Format("ActSum_SiteBlock", LocalizationManager.GetEnumLabel(NetworkBlockAction), Truncate(BlockedDomains, 30)),
                ActionType.SendWebhook => LocalizationManager.Format("ActSum_Webhook", Truncate(WebhookUrl, 34)),
                ActionType.SendEmailSummary => LocalizationManager.Format("ActSum_Email", EmailRecipient),
                ActionType.WriteCalendarEvent => LocalizationManager.Format("ActSum_Calendar", CalendarEventTitle),
                ActionType.CaptureWindowScreenshot => LocalizationManager.Format("ActSum_Screenshot", string.IsNullOrWhiteSpace(winTarget) ? "Active" : winTarget),
                ActionType.WriteDailyJournalTemplate => LocalizationManager.Format("ActSum_DailyJournal", Truncate(NoteContent, 30)),
                ActionType.CopyDailyStatsToClipboard => LocalizationManager.Get("ActSum_CopyDailyStats"),
                ActionType.SwitchContextProfile => LocalizationManager.Format("ActSum_SwitchProfile", string.IsNullOrWhiteSpace(TargetContextProfileName) ? TargetContextProfileId?.ToString() ?? "?" : TargetContextProfileName),
                ActionType.PluginAction => LocalizationManager.Format("ActSum_Plugin", string.IsNullOrWhiteSpace(PluginId) ? "?" : PluginId, string.IsNullOrWhiteSpace(PluginComponentId) ? "?" : PluginComponentId),
                _ => Type.ToString()
            };
        }
    }

    private static string Truncate(string text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return text.Length <= max ? text : text[..max] + "...";
    }

    public ActionConfig Clone()
    {
        return new ActionConfig
        {
            Order = Order,
            Type = Type,
            ExecutablePathOrProcess = ExecutablePathOrProcess,
            Arguments = Arguments,
            AllowForceKillOnTimeout = AllowForceKillOnTimeout,
            FolderPath = FolderPath,
            Url = Url,
            NotificationTitle = NotificationTitle,
            NotificationMessage = NotificationMessage,
            DelaySeconds = DelaySeconds,
            CommandText = CommandText,
            WorkingDirectory = WorkingDirectory,
            RequireConfirmation = RequireConfirmation,
            TargetWindowTitle = TargetWindowTitle,
            TargetTabId = TargetTabId,
            TitleMatchMode = TitleMatchMode,
            ClipboardText = ClipboardText,
            NoteFileName = NoteFileName,
            NoteContent = NoteContent,
            TargetRuleId = TargetRuleId,
            TargetRuleName = TargetRuleName,
            StepId = StepId,
            VariableKey = VariableKey,
            VariableScope = VariableScope,
            VariableDataType = VariableDataType,
            VariableOperation = VariableOperation,
            VariableValue = VariableValue,
            VolumePercent = VolumePercent,
            VolumeMute = VolumeMute,
            BrightnessPercent = BrightnessPercent,
            PowerPlan = PowerPlan,
            FocusAssistEnable = FocusAssistEnable,
            DesktopDirection = DesktopDirection,
            WindowLayout = WindowLayout,
            TargetMonitorIndex = TargetMonitorIndex,
            AlwaysOnTopEnable = AlwaysOnTopEnable,
            SourceFilePath = SourceFilePath,
            DestinationPath = DestinationPath,
            RenamePattern = RenamePattern,
            CleanMaxAgeHours = CleanMaxAgeHours,
            VpnName = VpnName,
            VpnDisconnect = VpnDisconnect,
            BlockedDomains = BlockedDomains,
            BlockDurationMinutes = BlockDurationMinutes,
            NetworkBlockAction = NetworkBlockAction,
            WebhookUrl = WebhookUrl,
            WebhookPayloadTemplate = WebhookPayloadTemplate,
            EmailRecipient = EmailRecipient,
            EmailSubject = EmailSubject,
            EmailBodyTemplate = EmailBodyTemplate,
            CalendarEventTitle = CalendarEventTitle,
            CalendarDurationMinutes = CalendarDurationMinutes,
            TargetContextProfileId = TargetContextProfileId,
            TargetContextProfileName = TargetContextProfileName,
            PluginId = PluginId,
            PluginComponentId = PluginComponentId,
            PluginParameters = new Dictionary<string, string>(PluginParameters, StringComparer.OrdinalIgnoreCase)
        };
    }
}
