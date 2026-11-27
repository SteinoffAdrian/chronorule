namespace ChronoRule.Core.Models;

public sealed class ContextProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#6366F1";
    public bool IsDefault { get; set; }
    public bool IsEnabled { get; set; } = true;

    // Runtime behavior overrides when this profile is active
    public bool SuppressNotifications { get; set; }
    public WindowLayoutPreset WindowLayoutPreset { get; set; } = WindowLayoutPreset.CenterFocus;

    // Automatic context matching criteria (evaluated on event transitions)
    public string AutoMatchWifiSsids { get; set; } = string.Empty;
    public string AutoMatchProcessNames { get; set; } = string.Empty;
    public bool AutoMatchOnlyOnBattery { get; set; }
    public bool AutoMatchRequiresExternalMonitor { get; set; }
    public bool AutoMatchCameraOrMicActive { get; set; }
    public string AutoMatchTimeStart { get; set; } = string.Empty;
    public string AutoMatchTimeEnd { get; set; } = string.Empty;

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public ContextProfile Clone() => (ContextProfile)MemberwiseClone();
}
