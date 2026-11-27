using System.Globalization;

namespace ChronoRule.Core.Services;

public static class ContrastHelper
{
    public static (byte R, byte G, byte B) ParseHexColor(string? hex, string fallbackHex = "#0F172A")
    {
        if (TryParseHexColor(hex, out var rgb))
        {
            return rgb;
        }
        return TryParseHexColor(fallbackHex, out var fb) ? fb : ((byte)15, (byte)23, (byte)42);
    }

    public static bool TryParseHexColor(string? hex, out (byte R, byte G, byte B) rgb)
    {
        rgb = default;
        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        var span = hex.Trim().TrimStart('#');
        if (span.Length == 8)
        {
            span = span[2..]; // Strip alpha if #AARRGGBB
        }
        else if (span.Length == 3)
        {
            span = $"{span[0]}{span[0]}{span[1]}{span[1]}{span[2]}{span[2]}";
        }

        if (span.Length != 6)
        {
            return false;
        }

        if (byte.TryParse(span[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) &&
            byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) &&
            byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            rgb = (r, g, b);
            return true;
        }

        return false;
    }

    public static string ToHex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    public static double GetRelativeLuminance(byte r, byte g, byte b)
    {
        static double Linearize(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.03928
                ? s / 12.92
                : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Linearize(r)) + (0.7152 * Linearize(g)) + (0.0722 * Linearize(b));
    }

    public static double GetContrastRatio(
        (byte R, byte G, byte B) first,
        (byte R, byte G, byte B) second)
    {
        double l1 = GetRelativeLuminance(first.R, first.G, first.B);
        double l2 = GetRelativeLuminance(second.R, second.G, second.B);
        double brighter = Math.Max(l1, l2);
        double darker = Math.Min(l1, l2);
        return (brighter + 0.05) / (darker + 0.05);
    }

    public static double GetContrastRatio(string backgroundHex, string foregroundHex)
    {
        var bg = ParseHexColor(backgroundHex);
        var fg = ParseHexColor(foregroundHex);
        return GetContrastRatio(bg, fg);
    }

    public static bool AreColorsTooSimilar(string backgroundHex, string foregroundHex, double minContrastRatio = 4.5)
    {
        return GetContrastRatio(backgroundHex, foregroundHex) < minContrastRatio;
    }

    /// <summary>
    /// Guarantees readable foreground color against the given background.
    /// If preferredFgHex is the same or too close in luminance/color to bgHex, flips automatically
    /// to the opposite high-contrast candidate (light vs dark).
    /// </summary>
    public static string ResolveContrastingForegroundHex(
        string bgHex,
        string preferredFgHex,
        string lightFallbackHex = "#F8FAFC",
        string darkFallbackHex = "#0B1120",
        double minContrastRatio = 4.5)
    {
        var bg = ParseHexColor(bgHex);
        var preferred = ParseHexColor(preferredFgHex);

        if (GetContrastRatio(bg, preferred) >= minContrastRatio)
        {
            return ToHex(preferred.R, preferred.G, preferred.B);
        }

        var light = ParseHexColor(lightFallbackHex, "#FFFFFF");
        var dark = ParseHexColor(darkFallbackHex, "#000000");

        double lightRatio = GetContrastRatio(bg, light);
        double darkRatio = GetContrastRatio(bg, dark);

        var best = lightRatio >= darkRatio ? light : dark;
        double bestRatio = Math.Max(lightRatio, darkRatio);

        if (bestRatio < minContrastRatio)
        {
            var white = ((byte)255, (byte)255, (byte)255);
            var black = ((byte)0, (byte)0, (byte)0);
            double wRatio = GetContrastRatio(bg, white);
            double bRatio = GetContrastRatio(bg, black);
            best = wRatio >= bRatio ? white : black;
        }

        return ToHex(best.R, best.G, best.B);
    }

    public static string GetContrastingBlackOrWhiteHex(string bgHex)
    {
        return ResolveContrastingForegroundHex(bgHex, "#FFFFFF", "#FFFFFF", "#0F172A", 4.5);
    }

    public static string BlendHex(string baseHex, string targetHex, double amount)
    {
        amount = Math.Clamp(amount, 0.0, 1.0);
        var a = ParseHexColor(baseHex);
        var b = ParseHexColor(targetHex);

        byte r = (byte)Math.Round(a.R + ((b.R - a.R) * amount));
        byte g = (byte)Math.Round(a.G + ((b.G - a.G) * amount));
        byte bl = (byte)Math.Round(a.B + ((b.B - a.B) * amount));
        return ToHex(r, g, bl);
    }

    public static bool MeetsWcagAA(string backgroundHex, string foregroundHex, bool largeText = false)
    {
        double minimum = largeText ? 3.0 : 4.5;
        return GetContrastRatio(backgroundHex, foregroundHex) >= minimum;
    }

    /// <summary>
    /// Iteratively shifts an accent/semantic color toward white or deep slate until it achieves at least
    /// <paramref name="minContrastRatio"/> against <paramref name="surfaceBgHex"/>, keeping its hue recognizable.
    /// </summary>
    public static string EnsureContrastingAccentHex(
        string surfaceBgHex,
        string accentHex,
        double minContrastRatio = 3.2)
    {
        var bg = ParseHexColor(surfaceBgHex);
        var accent = ParseHexColor(accentHex, "#6366F1");
        if (GetContrastRatio(bg, accent) >= minContrastRatio)
        {
            return ToHex(accent.R, accent.G, accent.B);
        }

        double bgLum = GetRelativeLuminance(bg.R, bg.G, bg.B);
        string targetHex = bgLum < 0.35 ? "#FFFFFF" : "#0B1120";
        string startHex = ToHex(accent.R, accent.G, accent.B);

        for (int step = 1; step <= 18; step++)
        {
            double amount = step * 0.05;
            var candidateHex = BlendHex(startHex, targetHex, amount);
            if (GetContrastRatio(surfaceBgHex, candidateHex) >= minContrastRatio)
            {
                return candidateHex;
            }
        }

        return ResolveContrastingForegroundHex(surfaceBgHex, startHex, "#F8FAFC", "#0F172A", minContrastRatio);
    }

    public static string EnsureMinContrastOnSurfaceHex(
        string surfaceBgHex,
        string foregroundHex,
        double minContrastRatio = 4.5)
    {
        return EnsureContrastingAccentHex(surfaceBgHex, foregroundHex, minContrastRatio);
    }
}
