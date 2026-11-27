using ChronoRule.Core.Services;

namespace ChronoRule.Core.Models;

public sealed class ActivitySession
{
    public long Id { get; set; }
    public long ApplicationId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ApplicationName { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string CategoryColorHex { get; set; } = "#64748B";
    public DateTime StartTimeUtc { get; set; }
    public DateTime EndTimeUtc { get; set; }
    public long DurationSeconds { get; set; }
    public SessionState State { get; set; }
    public bool IsIdle { get; set; }
    public string? WindowTitle { get; set; }
    public string? TabIdentifier { get; set; }

    public DateTime StartTimeLocal => StartTimeUtc.ToLocalTime();
    public DateTime EndTimeLocal => EndTimeUtc.ToLocalTime();

    public string ResolvedTabIdentifier => !string.IsNullOrWhiteSpace(TabIdentifier)
        ? TabIdentifier
        : TabIdentityService.ComputeTabUniqueId(ProcessName, WindowTitle);
}

public sealed class ForegroundWindowInfo
{
    public IntPtr WindowHandle { get; init; }
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string ExecutablePath { get; init; } = string.Empty;
    public string ApplicationName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string TabUniqueId { get; init; } = string.Empty;
    public bool IsElevatedOrRestricted { get; init; }

    public string ResolvedTabUniqueId => !string.IsNullOrWhiteSpace(TabUniqueId)
        ? TabUniqueId
        : TabIdentityService.ComputeTabUniqueId(ProcessName, WindowTitle);
}

public sealed class OpenWindowInfo
{
    public IntPtr WindowHandle { get; init; }
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = string.Empty;
    public string ApplicationName { get; init; } = string.Empty;
    public string WindowTitle { get; init; } = string.Empty;
    public string TabUniqueId { get; init; } = string.Empty;

    public string DisplaySummary => string.IsNullOrWhiteSpace(WindowTitle)
        ? $"{ApplicationName} ({ProcessName}) · {TabUniqueId}"
        : $"{WindowTitle} [{ProcessName}] · {TabUniqueId}";
}
