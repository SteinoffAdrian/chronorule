using System.Text.Json.Serialization;
using ChronoRule.Core.Localization;

namespace ChronoRule.Core.Models;

public sealed class TriggerConfig
{
    public TriggerType Type { get; set; } = TriggerType.Schedule;
    public TimeSpan ScheduleTime { get; set; } = new(9, 0, 0);
    public ScheduleRecurrence Recurrence { get; set; } = ScheduleRecurrence.Daily;
    public List<DayOfWeek> DaysOfWeek { get; set; } = new();
    public DateTime? OneTimeDateLocal { get; set; }

    public string TargetProcessName { get; set; } = string.Empty;
    public string TargetWindowTitle { get; set; } = string.Empty;
    public string TargetTabId { get; set; } = string.Empty;
    public TitleMatchMode TitleMatchMode { get; set; } = TitleMatchMode.Contains;

    public int ThresholdMinutes { get; set; } = 15;
    public int IntervalMinutes { get; set; } = 30;
    public int MinimumIdleMinutesForResume { get; set; } = 10;

    // v4 Part 3: Hardware, Network, Files, Media, Clipboard & Context Profiles
    public WifiTriggerMode WifiMode { get; set; } = WifiTriggerMode.AnyChange;
    public string TargetWifiSsid { get; set; } = string.Empty;
    public int BatteryPercentThreshold { get; set; } = 20;
    public bool RequirePluggedIn { get; set; }
    public bool RequireExternalMonitorConnected { get; set; } = true;
    public AudioTriggerMode AudioMode { get; set; } = AudioTriggerMode.Connected;
    public bool SessionLocked { get; set; } = true;
    public string WatchedFolderPath { get; set; } = string.Empty;
    public string WatchedFileExtension { get; set; } = "*";
    public MediaDeviceKind MediaKind { get; set; } = MediaDeviceKind.Any;
    public bool MediaExpectActive { get; set; } = true;
    public Guid? TargetContextProfileId { get; set; }
    public string TargetContextProfileName { get; set; } = string.Empty;

    // v4 Part 4: Plugin Trigger extension fields
    public string PluginId { get; set; } = string.Empty;
    public string PluginComponentId { get; set; } = string.Empty;
    public Dictionary<string, string> PluginParameters { get; set; } = new();

    [JsonIgnore]
    public string Summary => GetSummary();

    public string GetSummary()
    {
        var daysText = DaysOfWeek.Count > 0
            ? string.Join(", ", DaysOfWeek.Select(LocalizationManager.GetShortDay))
            : LocalizationManager.Get("Day_None");

        var tabTarget = !string.IsNullOrWhiteSpace(TargetTabId)
            ? $"[{TargetTabId}]"
            : (!string.IsNullOrWhiteSpace(TargetWindowTitle) ? $"\"{TargetWindowTitle}\"" : TargetProcessName);

        return Type switch
        {
            TriggerType.Schedule when Recurrence == ScheduleRecurrence.Daily =>
                LocalizationManager.Format("Sum_Trig_Daily", $"{ScheduleTime:hh\\:mm}"),
            TriggerType.Schedule when Recurrence == ScheduleRecurrence.Weekdays =>
                LocalizationManager.Format("Sum_Trig_Weekdays", $"{ScheduleTime:hh\\:mm}"),
            TriggerType.Schedule when Recurrence == ScheduleRecurrence.Weekends =>
                LocalizationManager.Format("Sum_Trig_Weekends", $"{ScheduleTime:hh\\:mm}"),
            TriggerType.Schedule when Recurrence == ScheduleRecurrence.Weekly =>
                LocalizationManager.Format("Sum_Trig_Weekly", daysText, $"{ScheduleTime:hh\\:mm}"),
            TriggerType.Schedule when Recurrence == ScheduleRecurrence.Once =>
                LocalizationManager.Format("Sum_Trig_Once", (OneTimeDateLocal ?? DateTime.Today).ToString("dd/MM/yyyy"), $"{ScheduleTime:hh\\:mm}"),
            TriggerType.ApplicationStarted => LocalizationManager.Format("Sum_Trig_AppStarted", TargetProcessName),
            TriggerType.ApplicationClosed => LocalizationManager.Format("Sum_Trig_AppClosed", TargetProcessName),
            TriggerType.ApplicationFocused => string.IsNullOrWhiteSpace(TargetWindowTitle) && string.IsNullOrWhiteSpace(TargetTabId)
                ? LocalizationManager.Format("Sum_Trig_AppFocused", TargetProcessName)
                : LocalizationManager.Format("Trig_TabFocusedFormat", tabTarget),
            TriggerType.IdleTimeReached => LocalizationManager.Format("Sum_Trig_IdleReached", ThresholdMinutes),
            TriggerType.ActivityResumed => LocalizationManager.Format("Sum_Trig_ActivityResumed", MinimumIdleMinutesForResume),
            TriggerType.SystemStartup => LocalizationManager.Get("Sum_Trig_SystemStartup"),
            TriggerType.ContinuousActivityReached => LocalizationManager.Format("Sum_Trig_Continuous", ThresholdMinutes),
            TriggerType.WindowTitleChanged => LocalizationManager.Format("Trig_TitleChangedFormat", string.IsNullOrWhiteSpace(tabTarget) ? "*" : tabTarget),
            TriggerType.TabFocused => LocalizationManager.Format("Trig_TabFocusedFormat", tabTarget),
            TriggerType.PeriodicInterval => LocalizationManager.Format("Trig_IntervalFormat", IntervalMinutes),
            TriggerType.DailyActiveReached => LocalizationManager.Format("Trig_DailyActiveFormat", ThresholdMinutes),
            TriggerType.WindowTitleClosed => LocalizationManager.Format("Trig_TabClosedFormat", tabTarget),
            TriggerType.WifiChanged => LocalizationManager.Format(
                "TrigSum_WifiChanged",
                LocalizationManager.GetEnumLabel(WifiMode),
                string.IsNullOrWhiteSpace(TargetWifiSsid) ? "*" : TargetWifiSsid),
            TriggerType.BatteryLowOrPowerChanged => RequirePluggedIn
                ? LocalizationManager.Get("TrigSum_PowerPlugged")
                : LocalizationManager.Format("TrigSum_BatteryLow", BatteryPercentThreshold),
            TriggerType.ExternalMonitorChanged => RequireExternalMonitorConnected
                ? LocalizationManager.Get("TrigSum_MonitorConnected")
                : LocalizationManager.Get("TrigSum_MonitorDisconnected"),
            TriggerType.AudioDeviceChanged => LocalizationManager.Format(
                "TrigSum_AudioChanged",
                LocalizationManager.GetEnumLabel(AudioMode)),
            TriggerType.SessionLockChanged => SessionLocked
                ? LocalizationManager.Get("TrigSum_SessionLocked")
                : LocalizationManager.Get("TrigSum_SessionUnlocked"),
            TriggerType.UsbDriveInserted => LocalizationManager.Get("TrigSum_UsbInserted"),
            TriggerType.WatchedFolderFileCreated => LocalizationManager.Format(
                "TrigSum_FolderFile",
                WatchedFolderPath,
                string.IsNullOrWhiteSpace(WatchedFileExtension) ? "*" : WatchedFileExtension),
            TriggerType.ClipboardChanged => LocalizationManager.Get("TrigSum_ClipboardChanged"),
            TriggerType.CameraOrMicActiveChanged => LocalizationManager.Format(
                "TrigSum_MediaChanged",
                LocalizationManager.GetEnumLabel(MediaKind)),
            TriggerType.ContextProfileChanged => LocalizationManager.Format(
                "TrigSum_ProfileChanged",
                string.IsNullOrWhiteSpace(TargetContextProfileName) ? "*" : TargetContextProfileName),
            TriggerType.PluginEvent => LocalizationManager.Format(
                "TrigSum_PluginEvent",
                string.IsNullOrWhiteSpace(PluginId) ? "?" : PluginId,
                string.IsNullOrWhiteSpace(PluginComponentId) ? "?" : PluginComponentId),
            TriggerType.ManualOnly => LocalizationManager.Get("Sum_Trig_Manual"),
            _ => Type.ToString()
        };
    }

    public TriggerConfig Clone()
    {
        return new TriggerConfig
        {
            Type = Type,
            ScheduleTime = ScheduleTime,
            Recurrence = Recurrence,
            DaysOfWeek = new List<DayOfWeek>(DaysOfWeek),
            OneTimeDateLocal = OneTimeDateLocal,
            TargetProcessName = TargetProcessName,
            TargetWindowTitle = TargetWindowTitle,
            TargetTabId = TargetTabId,
            TitleMatchMode = TitleMatchMode,
            ThresholdMinutes = ThresholdMinutes,
            IntervalMinutes = IntervalMinutes,
            MinimumIdleMinutesForResume = MinimumIdleMinutesForResume,
            WifiMode = WifiMode,
            TargetWifiSsid = TargetWifiSsid,
            BatteryPercentThreshold = BatteryPercentThreshold,
            RequirePluggedIn = RequirePluggedIn,
            RequireExternalMonitorConnected = RequireExternalMonitorConnected,
            AudioMode = AudioMode,
            SessionLocked = SessionLocked,
            WatchedFolderPath = WatchedFolderPath,
            WatchedFileExtension = WatchedFileExtension,
            MediaKind = MediaKind,
            MediaExpectActive = MediaExpectActive,
            TargetContextProfileId = TargetContextProfileId,
            TargetContextProfileName = TargetContextProfileName,
            PluginId = PluginId,
            PluginComponentId = PluginComponentId,
            PluginParameters = new Dictionary<string, string>(PluginParameters, StringComparer.OrdinalIgnoreCase)
        };
    }
}
