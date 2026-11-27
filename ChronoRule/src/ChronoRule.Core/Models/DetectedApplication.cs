namespace ChronoRule.Core.Models;

public sealed class DetectedApplication
{
    public long Id { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = "Otros";
    public string CategoryColorHex { get; set; } = "#64748B";
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public bool IsExcluded { get; set; }
}
