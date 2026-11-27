using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class SettingsService : ISettingsService
{
    private readonly IStartupService _startupService;
    private readonly IAppLogger _logger;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public AppSettings Current { get; private set; } = new();
    public string SettingsFilePath { get; }

    public event EventHandler<AppSettings>? SettingsChanged;

    public SettingsService(IStartupService startupService, IAppLogger logger, string? baseDirectory = null)
    {
        _startupService = startupService;
        _logger = logger;

        var storageDir = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChronoRule")
            : baseDirectory;

        Directory.CreateDirectory(storageDir);
        SettingsFilePath = Path.Combine(storageDir, "settings.json");

        Current.StorageDirectory = storageDir;
        LocalizationManager.SetLanguage(Current.Language);
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                var json = await File.ReadAllTextAsync(SettingsFilePath, ct).ConfigureAwait(false);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    Normalize(loaded);
                    Current = loaded;
                }
            }
            else
            {
                Normalize(Current);
                await PersistInternalAsync(Current, ct).ConfigureAwait(false);
            }

            Current.StartWithWindows = _startupService.IsStartupEnabled();
            LocalizationManager.SetLanguage(Current.Language);
        }
        catch (Exception ex)
        {
            _logger.Error(nameof(SettingsService), "Error cargando configuración; se usarán valores predeterminados.", ex);
            Normalize(Current);
            LocalizationManager.SetLanguage(Current.Language);
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Normalize(settings);

            if (settings.StartWithWindows != _startupService.IsStartupEnabled())
            {
                _startupService.SetStartupEnabled(settings.StartWithWindows);
            }

            await PersistInternalAsync(settings, ct).ConfigureAwait(false);
            Current = settings;
            LocalizationManager.SetLanguage(Current.Language);
        }
        finally
        {
            _ioLock.Release();
        }

        SettingsChanged?.Invoke(this, Current);
    }

    public async Task<AppSettings> ResetToDefaultsAsync(CancellationToken ct = default)
    {
        var defaults = new AppSettings
        {
            StorageDirectory = Current.StorageDirectory,
            HasCompletedOnboarding = Current.HasCompletedOnboarding,
            RespectSystemReducedMotion = true
        };
        await SaveAsync(defaults, ct).ConfigureAwait(false);
        return Current;
    }

    private async Task PersistInternalAsync(AppSettings settings, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(SettingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(settings, JsonOptions);
        await File.WriteAllTextAsync(SettingsFilePath, json, ct).ConfigureAwait(false);
    }

    private void Normalize(AppSettings settings)
    {
        if (!Enum.IsDefined(settings.Language))
        {
            settings.Language = AppLanguage.SpanishArgentina;
        }
        if (!Enum.IsDefined(settings.ThemeMode))
        {
            settings.ThemeMode = ThemeMode.Dark;
        }
        if (!Enum.IsDefined(settings.StyleProfile))
        {
            settings.StyleProfile = StyleProfile.ModernVibrant;
        }
        if (!Enum.IsDefined(settings.AccentPreset))
        {
            settings.AccentPreset = AccentPreset.ProfileDefault;
        }
        if (!ContrastHelper.TryParseHexColor(settings.CustomAccentHex, out _))
        {
            settings.CustomAccentHex = "#6366F1";
        }
        if (!Enum.IsDefined(settings.UiDensity))
        {
            settings.UiDensity = UiDensity.Normal;
        }
        if (!Enum.IsDefined(settings.CornerStyle))
        {
            settings.CornerStyle = CornerStyle.Balanced;
        }
        if (!Enum.IsDefined(settings.BorderContrast))
        {
            settings.BorderContrast = BorderContrastMode.Defined;
        }
        if (!Enum.IsDefined(settings.FontScale))
        {
            settings.FontScale = FontScaleMode.Normal;
        }

        if (settings.PowerSavingMode)
        {
            settings.DisableVisualEffects = true;
        }

        settings.DailyFocusGoalMinutes = Math.Clamp(settings.DailyFocusGoalMinutes, 15, 960);
        settings.BreakReminderMinutes = Math.Clamp(settings.BreakReminderMinutes, 5, 240);
        settings.MonitoringIntervalMs = Math.Clamp(settings.MonitoringIntervalMs, 250, 10000);
        settings.IdleThresholdSeconds = Math.Clamp(settings.IdleThresholdSeconds, 15, 7200);
        settings.DefaultRuleCooldownSeconds = Math.Clamp(settings.DefaultRuleCooldownSeconds, 0, 86400);
        settings.MaxAutomationRecursionDepth = Math.Clamp(settings.MaxAutomationRecursionDepth, 1, 10);
        settings.AutoArchiveDays = settings.AutoArchiveDays <= 0 ? 0 : Math.Clamp(settings.AutoArchiveDays, 7, 3650);
        settings.AutoBackupIntervalHours = Math.Clamp(settings.AutoBackupIntervalHours, 1, 720);
        settings.MaxBackupRetentionCount = Math.Clamp(settings.MaxBackupRetentionCount, 1, 100);
        settings.PrivacyTitleExclusionRules ??= string.Empty;
        settings.SyncFolderPath ??= string.Empty;

        settings.QuietHoursStart = NormalizeTimeString(settings.QuietHoursStart, "22:00");
        settings.QuietHoursEnd = NormalizeTimeString(settings.QuietHoursEnd, "07:00");
        settings.MaxNotificationsPerHour = Math.Clamp(settings.MaxNotificationsPerHour, 0, 1000);
        settings.MaxRuleExecutionsPerMinute = Math.Clamp(settings.MaxRuleExecutionsPerMinute, 0, 500);
        settings.UndoWindowMinutes = Math.Clamp(settings.UndoWindowMinutes, 1, 240);
        if (string.IsNullOrWhiteSpace(settings.PanicHotkeyModifiers))
        {
            settings.PanicHotkeyModifiers = "Ctrl+Alt+Shift";
        }
        if (string.IsNullOrWhiteSpace(settings.PanicHotkeyKey))
        {
            settings.PanicHotkeyKey = "P";
        }

        settings.LocalApiPort = Math.Clamp(settings.LocalApiPort, 1024, 65535);
        if (string.IsNullOrWhiteSpace(settings.LocalApiToken))
        {
            settings.LocalApiToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        }
        settings.DryRunDefaultDays = Math.Clamp(settings.DryRunDefaultDays, 1, 365);
        if (!Enum.IsDefined(settings.AiAssistantProvider))
        {
            settings.AiAssistantProvider = AiAssistantProvider.OpenAiCompatible;
        }
        settings.AiEndpointUrl = string.IsNullOrWhiteSpace(settings.AiEndpointUrl)
            ? (settings.AiAssistantProvider == AiAssistantProvider.Gemini
                ? "https://generativelanguage.googleapis.com/v1beta/models/gemini-2.5-flash:generateContent"
                : "https://api.openai.com/v1/chat/completions")
            : settings.AiEndpointUrl.Trim();
        settings.AiModelName ??= string.Empty;
        settings.EncryptedAiApiKey ??= string.Empty;

        // v4 Part 5 normalization
        settings.DeepFocusThresholdMinutes = Math.Clamp(settings.DeepFocusThresholdMinutes, 10, 240);
        var defaultWeights = AppSettings.CreateDefaultCategoryFocusWeights();
        var normalizedWeights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (settings.CategoryFocusWeights is not null)
        {
            foreach (var kv in settings.CategoryFocusWeights)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                {
                    normalizedWeights[kv.Key.Trim()] = Math.Round(Math.Clamp(kv.Value, 0.0, 2.0), 2);
                }
            }
        }
        foreach (var kv in defaultWeights)
        {
            normalizedWeights.TryAdd(kv.Key, kv.Value);
        }
        settings.CategoryFocusWeights = normalizedWeights;

        settings.AutoDailyReportTime = NormalizeTimeString(settings.AutoDailyReportTime, "20:00");
        if (!Enum.IsDefined(settings.AutoWeeklyReportDay))
        {
            settings.AutoWeeklyReportDay = DayOfWeek.Sunday;
        }
        settings.AutoReportRecipientEmail ??= string.Empty;
        settings.LastAutoDailyReportDate ??= string.Empty;
        settings.LastAutoWeeklyReportWeekKey ??= string.Empty;

        var cardsById = new Dictionary<string, DashboardCardConfig>(StringComparer.OrdinalIgnoreCase);
        if (settings.DashboardCards is not null)
        {
            foreach (var card in settings.DashboardCards)
            {
                if (!string.IsNullOrWhiteSpace(card.CardId) &&
                    DashboardCardIds.DefaultOrder.Contains(card.CardId, StringComparer.OrdinalIgnoreCase) &&
                    !cardsById.ContainsKey(card.CardId))
                {
                    cardsById[card.CardId] = new DashboardCardConfig
                    {
                        CardId = DashboardCardIds.DefaultOrder.First(d => d.Equals(card.CardId, StringComparison.OrdinalIgnoreCase)),
                        IsVisible = card.IsVisible,
                        Order = card.Order
                    };
                }
            }
        }
        int nextOrder = cardsById.Count;
        foreach (var defaultCardId in DashboardCardIds.DefaultOrder)
        {
            if (!cardsById.ContainsKey(defaultCardId))
            {
                cardsById[defaultCardId] = new DashboardCardConfig
                {
                    CardId = defaultCardId,
                    IsVisible = true,
                    Order = nextOrder++
                };
            }
        }
        settings.DashboardCards = cardsById.Values
            .OrderBy(c => c.Order)
            .Select((c, idx) => { c.Order = idx; return c; })
            .ToList();

        if (string.IsNullOrWhiteSpace(settings.CommandPaletteHotkeyModifiers)) settings.CommandPaletteHotkeyModifiers = "Ctrl+Alt";
        if (string.IsNullOrWhiteSpace(settings.CommandPaletteHotkeyKey)) settings.CommandPaletteHotkeyKey = "K";
        if (string.IsNullOrWhiteSpace(settings.GuestModeHotkeyModifiers)) settings.GuestModeHotkeyModifiers = "Ctrl+Alt+Shift";
        if (string.IsNullOrWhiteSpace(settings.GuestModeHotkeyKey)) settings.GuestModeHotkeyKey = "G";
        if (string.IsNullOrWhiteSpace(settings.CycleProfileHotkeyModifiers)) settings.CycleProfileHotkeyModifiers = "Ctrl+Alt+Shift";
        if (string.IsNullOrWhiteSpace(settings.CycleProfileHotkeyKey)) settings.CycleProfileHotkeyKey = "M";
        if (string.IsNullOrWhiteSpace(settings.ToggleAutomationHotkeyModifiers)) settings.ToggleAutomationHotkeyModifiers = "Ctrl+Alt+Shift";
        if (string.IsNullOrWhiteSpace(settings.ToggleAutomationHotkeyKey)) settings.ToggleAutomationHotkeyKey = "A";

        if (string.IsNullOrWhiteSpace(settings.StorageDirectory))
        {
            settings.StorageDirectory = Path.GetDirectoryName(SettingsFilePath)
                ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ChronoRule");
        }
    }

    private static string NormalizeTimeString(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }
        return TimeSpan.TryParse(raw.Trim(), out var parsed)
            ? new TimeSpan(parsed.Hours, parsed.Minutes, 0).ToString(@"hh\:mm")
            : fallback;
    }
}
