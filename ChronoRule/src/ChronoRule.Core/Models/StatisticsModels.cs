namespace ChronoRule.Core.Models;

public sealed class StatsFilter
{
    public DateTime StartDateLocal { get; set; } = DateTime.Today;
    public DateTime EndDateLocal { get; set; } = DateTime.Today;
    public long? CategoryId { get; set; }
    public string? ProcessName { get; set; }
    public bool IncludeIdle { get; set; }
}

public sealed class AppUsageStat
{
    public long ApplicationId { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string ApplicationName { get; set; } = string.Empty;
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string CategoryColorHex { get; set; } = "#64748B";
    public long TotalSeconds { get; set; }
    public int SessionCount { get; set; }
    public double Percentage { get; set; }
}

public sealed class CategoryUsageStat
{
    public long CategoryId { get; set; }
    public string CategoryName { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#64748B";
    public long TotalSeconds { get; set; }
    public int SessionCount { get; set; }
    public double Percentage { get; set; }
}

public sealed class DailyComparisonPoint
{
    public DateTime DateLocal { get; set; }
    public string DayLabel { get; set; } = string.Empty;
    public long ActiveSeconds { get; set; }
    public long IdleSeconds { get; set; }
    public int SessionCount { get; set; }
    public double ActiveHours => Math.Round(ActiveSeconds / 3600.0, 2);
}

public sealed class DailyStatsSummary
{
    public DateTime DateLocal { get; set; }
    public long TotalActiveSeconds { get; set; }
    public long TotalIdleSeconds { get; set; }
    public int TotalSessions { get; set; }
    public List<AppUsageStat> TopApplications { get; set; } = new();
    public List<CategoryUsageStat> CategoryDistribution { get; set; } = new();
}

public sealed class WeeklyStatsSummary
{
    public DateTime WeekStartLocal { get; set; }
    public DateTime WeekEndLocal { get; set; }
    public long TotalActiveSeconds { get; set; }
    public long TotalIdleSeconds { get; set; }
    public long PreviousWeekActiveSeconds { get; set; }
    public double TrendPercentage { get; set; }
    public List<DailyComparisonPoint> DailyBreakdown { get; set; } = new();
    public List<AppUsageStat> TopApplications { get; set; } = new();
    public List<CategoryUsageStat> CategoryDistribution { get; set; } = new();
}
