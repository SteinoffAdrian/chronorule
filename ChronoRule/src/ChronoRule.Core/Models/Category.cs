namespace ChronoRule.Core.Models;

public sealed class Category
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#64748B";
    public bool IsDefault { get; set; }
    public int SortOrder { get; set; }
}
