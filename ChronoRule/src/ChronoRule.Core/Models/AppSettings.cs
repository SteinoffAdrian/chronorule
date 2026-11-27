using System.IO;

namespace ChronoRule.Core.Models;

public sealed class AppSettings
{
    public AppLanguage Language { get; set; } = AppLanguage.SpanishArgentina;
    public ThemeMode ThemeMode { get; set; } = ThemeMode.Dark;
    public StyleProfile StyleProfile { get; set; } = StyleProfile.ModernVibrant;
    public AccentPreset AccentPreset { get; set; } = AccentPreset.ProfileDefault;
    public string CustomAccentHex { get; set; } = "#6366F1";
    public UiDensity UiDensity { get; set; } = UiDensity.Normal;
    public CornerStyle CornerStyle { get; set; } = CornerStyle.Balanced;
    public BorderContrastMode BorderContrast { get; set; } = BorderContrastMode.Defined;
    public FontScaleMode FontScale { get; set; } = FontScaleMode.Normal;
    public bool CompactSidebar { get; set; } = false;

    // Performance & Power Saving (v4)
    public bool PowerSavingMode { get; set; } = false;
    public bool DisableVisualEffects { get; set; } = false;
    public bool UseEventDrivenMonitoring { get; set; } = true;
    public int AutoArchiveDays { get; set; } = 90;
    public bool AutoCompactDatabase { get; set; } = true;

    public int DailyFocusGoalMinutes { get; set; } = 240;
    public bool EnableBreakReminder { get; set; } = false;
    public int BreakReminderMinutes { get; set; } = 50;
    public bool ConfirmBeforeExit { get; set; } = false;

    public int MonitoringIntervalMs { get; set; } = 1000;
    public int IdleThresholdSeconds { get; set; } = 180;
    public bool ExcludeIdleFromStatistics { get; set; } = true;
    public bool RecordIdleSeparately { get; set; } = true;
    public bool CaptureWindowTitles { get; set; } = false;

    // Privacy Controls (v4)
    public bool CountOnlyMode { get; set; } = false;
    public bool EncryptWindowTitles { get; set; } = false;
    public string PrivacyTitleExclusionRules { get; set; } = "incognito, inprivate, incognito mode, contraseña, password, banco, bitwarden, 1password, keepass";
    public bool IsGuestMode { get; set; } = false;

    // Backups & Two-PC Folder Sync (v4)
    public bool AutoBackupEnabled { get; set; } = true;
    public int AutoBackupIntervalHours { get; set; } = 24;
    public int MaxBackupRetentionCount { get; set; } = 10;
    public bool IncludeHistoryInBackup { get; set; } = true;
    public bool AutoSyncEnabled { get; set; } = false;
    public string SyncFolderPath { get; set; } = string.Empty;

    public bool StartWithWindows { get; set; } = false;
    public bool MinimizeToTray { get; set; } = true;
    public bool EnableNotifications { get; set; } = true;
    public bool AllowCustomCommands { get; set; } = false;
    public bool ConfirmDestructiveActions { get; set; } = true;
    public int DefaultRuleCooldownSeconds { get; set; } = 30;
    public int MaxAutomationRecursionDepth { get; set; } = 3;

    // Conflict Control, Quiet Hours, Rate Limits, Panic & Undo (v4 Part 2)
    public bool QuietHoursEnabled { get; set; } = false;
    public string QuietHoursStart { get; set; } = "22:00";
    public string QuietHoursEnd { get; set; } = "07:00";
    public int MaxNotificationsPerHour { get; set; } = 30;
    public int MaxRuleExecutionsPerMinute { get; set; } = 20;
    public bool PanicHotkeyEnabled { get; set; } = true;
    public string PanicHotkeyModifiers { get; set; } = "Ctrl+Alt+Shift";
    public string PanicHotkeyKey { get; set; } = "P";
    public bool UndoEnabled { get; set; } = true;
    public int UndoWindowMinutes { get; set; } = 15;

    // Context Profiles & Part 3 Integration Settings (v4 Part 3)
    public bool AutoSwitchContextProfiles { get; set; } = true;
    public Guid? ActiveContextProfileId { get; set; }
    public bool FocusAssistEnabled { get; set; } = false;
    public string DefaultWebhookUrl { get; set; } = string.Empty;
    public string CalendarOutputFolder { get; set; } = string.Empty;
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    public bool SmtpUseSsl { get; set; } = true;
    public string SmtpUsername { get; set; } = string.Empty;
    public string SmtpFromEmail { get; set; } = string.Empty;

    // v4 Part 4: Local API, Dry-Run Simulator & Optional External AI Assistant (disabled by default)
    public bool LocalApiEnabled { get; set; } = false;
    public int LocalApiPort { get; set; } = 47831;
    public string LocalApiToken { get; set; } = string.Empty;
    public int DryRunDefaultDays { get; set; } = 14;
    public bool EnableExternalAiRuleAssistant { get; set; } = false;
    public AiAssistantProvider AiAssistantProvider { get; set; } = AiAssistantProvider.OpenAiCompatible;
    public string AiEndpointUrl { get; set; } = "https://api.openai.com/v1/chat/completions";
    public string AiModelName { get; set; } = "gpt-4o-mini";
    public string EncryptedAiApiKey { get; set; } = string.Empty;

    // v4 Part 5: Focus Analytics, Scheduled Reports, Customizable Command Center & Global Hotkeys
    public int DeepFocusThresholdMinutes { get; set; } = 25;
    public Dictionary<string, double> CategoryFocusWeights { get; set; } = CreateDefaultCategoryFocusWeights();

    public bool AutoDailyReportEnabled { get; set; } = false;
    public string AutoDailyReportTime { get; set; } = "20:00";
    public bool AutoWeeklyReportEnabled { get; set; } = false;
    public DayOfWeek AutoWeeklyReportDay { get; set; } = DayOfWeek.Sunday;
    public bool AutoReportShowNotification { get; set; } = true;
    public bool AutoReportSendWebhook { get; set; } = false;
    public bool AutoReportSendEmail { get; set; } = false;
    public string AutoReportRecipientEmail { get; set; } = string.Empty;
    public string LastAutoDailyReportDate { get; set; } = string.Empty;
    public string LastAutoWeeklyReportWeekKey { get; set; } = string.Empty;

    public List<DashboardCardConfig> DashboardCards { get; set; } = CreateDefaultDashboardCards();

    public bool CommandPaletteHotkeyEnabled { get; set; } = true;
    public string CommandPaletteHotkeyModifiers { get; set; } = "Ctrl+Alt";
    public string CommandPaletteHotkeyKey { get; set; } = "K";

    public bool GuestModeHotkeyEnabled { get; set; } = false;
    public string GuestModeHotkeyModifiers { get; set; } = "Ctrl+Alt+Shift";
    public string GuestModeHotkeyKey { get; set; } = "G";

    public bool CycleProfileHotkeyEnabled { get; set; } = false;
    public string CycleProfileHotkeyModifiers { get; set; } = "Ctrl+Alt+Shift";
    public string CycleProfileHotkeyKey { get; set; } = "M";

    public bool ToggleAutomationHotkeyEnabled { get; set; } = false;
    public string ToggleAutomationHotkeyModifiers { get; set; } = "Ctrl+Alt+Shift";
    public string ToggleAutomationHotkeyKey { get; set; } = "A";

    // v4 Part 6: Visual Polish, Accessibility & Onboarding
    public bool RespectSystemReducedMotion { get; set; } = true;
    public bool HasCompletedOnboarding { get; set; } = false;

    public string StorageDirectory { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ChronoRule");

    public static Dictionary<string, double> CreateDefaultCategoryFocusWeights() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Estudio"] = 1.4,
        ["Trabajo"] = 1.4,
        ["Productividad"] = 1.3,
        ["Comunicación"] = 0.85,
        ["Navegación"] = 0.7,
        ["Otros"] = 0.8,
        ["Entretenimiento"] = 0.25,
        ["Gaming"] = 0.15
    };

    public static List<DashboardCardConfig> CreateDefaultDashboardCards()
    {
        var list = new List<DashboardCardConfig>();
        for (int i = 0; i < DashboardCardIds.DefaultOrder.Count; i++)
        {
            list.Add(new DashboardCardConfig
            {
                CardId = DashboardCardIds.DefaultOrder[i],
                IsVisible = true,
                Order = i
            });
        }
        return list;
    }

    public AppSettings Clone()
    {
        var copy = (AppSettings)MemberwiseClone();
        copy.CategoryFocusWeights = CategoryFocusWeights is not null
            ? new Dictionary<string, double>(CategoryFocusWeights, StringComparer.OrdinalIgnoreCase)
            : CreateDefaultCategoryFocusWeights();
        copy.DashboardCards = DashboardCards is not null
            ? DashboardCards.Select(c => c.Clone()).ToList()
            : CreateDefaultDashboardCards();
        return copy;
    }
}
