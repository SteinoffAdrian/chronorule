using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public static class TabIdentityService
{
    private static readonly Regex NotificationPrefixRegex = new(
        @"^\s*[\(\[]\d+[\)\]]\s*",
        RegexOptions.Compiled);

    private static readonly Regex UnsavedPrefixRegex = new(
        @"^\s*[●•\*]\s+",
        RegexOptions.Compiled);

    private static readonly Regex WhitespaceRegex = new(
        @"\s+",
        RegexOptions.Compiled);

    /// <summary>
    /// Normalizes a window/tab title by collapsing extra spaces and stripping transient
    /// notification badges like "(3) " or unsaved markers like "● ".
    /// </summary>
    public static string NormalizeTabTitle(string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return string.Empty;
        }

        var cleaned = NotificationPrefixRegex.Replace(rawTitle.Trim(), string.Empty);
        cleaned = UnsavedPrefixRegex.Replace(cleaned, string.Empty);
        cleaned = WhitespaceRegex.Replace(cleaned, " ").Trim();
        return cleaned;
    }

    /// <summary>
    /// Generates a deterministic, human-readable Unique Tab Identifier for any window/tab:
    /// e.g. "TAB-CHROME-4F9A2C" when a window title exists, or "APP-CHROME-A1B2" when process-only.
    /// </summary>
    public static string ComputeTabUniqueId(string? processName, string? windowTitle)
    {
        var normalizedProc = SecurityGuard.NormalizeProcessName(processName ?? string.Empty).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalizedProc))
        {
            return "APP-UNKNOWN-0000";
        }

        if (normalizedProc == "__idle__")
        {
            return "SYS-IDLE-0000";
        }

        var procTag = BuildProcessTag(normalizedProc);
        var normalizedTitle = NormalizeTabTitle(windowTitle);

        if (string.IsNullOrWhiteSpace(normalizedTitle))
        {
            var procHash = ComputeShortHash(normalizedProc, 4);
            return $"APP-{procTag}-{procHash}";
        }

        var composite = $"{normalizedProc}::{normalizedTitle.ToLowerInvariant()}";
        var tabHash = ComputeShortHash(composite, 6);
        return $"TAB-{procTag}-{tabHash}";
    }

    private static string BuildProcessTag(string normalizedProc)
    {
        var sb = new StringBuilder(8);
        foreach (var ch in normalizedProc)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(char.ToUpperInvariant(ch));
                if (sb.Length == 8) break;
            }
        }
        return sb.Length > 0 ? sb.ToString() : "APP";
    }

    private static string ComputeShortHash(string input, int hexLength)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        var hex = Convert.ToHexString(bytes);
        return hex[..Math.Min(hexLength, hex.Length)];
    }
}

public static class TextMatchHelper
{
    public static bool IsMatch(
        string? candidateTitle,
        string? candidateTabId,
        string? pattern,
        TitleMatchMode mode)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return false;
        }

        var trimmedPattern = pattern.Trim();

        if (mode == TitleMatchMode.TabId)
        {
            if (string.IsNullOrWhiteSpace(candidateTabId))
            {
                return false;
            }
            return string.Equals(candidateTabId.Trim(), trimmedPattern, StringComparison.OrdinalIgnoreCase);
        }

        if (string.IsNullOrWhiteSpace(candidateTitle))
        {
            return false;
        }

        var title = candidateTitle.Trim();

        return mode switch
        {
            TitleMatchMode.Contains => title.Contains(trimmedPattern, StringComparison.OrdinalIgnoreCase),
            TitleMatchMode.Exact => string.Equals(title, trimmedPattern, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(TabIdentityService.NormalizeTabTitle(title), TabIdentityService.NormalizeTabTitle(trimmedPattern), StringComparison.OrdinalIgnoreCase),
            TitleMatchMode.StartsWith => title.StartsWith(trimmedPattern, StringComparison.OrdinalIgnoreCase),
            TitleMatchMode.EndsWith => title.EndsWith(trimmedPattern, StringComparison.OrdinalIgnoreCase),
            TitleMatchMode.Regex => TryRegexMatch(title, trimmedPattern),
            _ => title.Contains(trimmedPattern, StringComparison.OrdinalIgnoreCase)
        };
    }

    public static bool MatchesWindowFilter(
        string? processName,
        string? windowTitle,
        string? tabUniqueId,
        string? filterProcess,
        string? filterTitle,
        string? filterTabId,
        TitleMatchMode matchMode)
    {
        bool hasProc = !string.IsNullOrWhiteSpace(filterProcess);
        bool hasTitle = !string.IsNullOrWhiteSpace(filterTitle);
        bool hasTabId = !string.IsNullOrWhiteSpace(filterTabId);

        if (!hasProc && !hasTitle && !hasTabId)
        {
            return false;
        }

        if (hasProc)
        {
            var expectedProc = SecurityGuard.NormalizeProcessName(filterProcess!);
            var actualProc = SecurityGuard.NormalizeProcessName(processName ?? string.Empty);
            if (!string.Equals(expectedProc, actualProc, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (hasTabId)
        {
            var effectiveId = !string.IsNullOrWhiteSpace(tabUniqueId)
                ? tabUniqueId
                : TabIdentityService.ComputeTabUniqueId(processName, windowTitle);
            if (!string.Equals(effectiveId, filterTabId!.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        if (hasTitle)
        {
            var effectiveId = !string.IsNullOrWhiteSpace(tabUniqueId)
                ? tabUniqueId
                : TabIdentityService.ComputeTabUniqueId(processName, windowTitle);
            if (!IsMatch(windowTitle, effectiveId, filterTitle, matchMode))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryRegexMatch(string input, string pattern)
    {
        try
        {
            return Regex.IsMatch(input, pattern, RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100));
        }
        catch
        {
            return false;
        }
    }
}

public static class PlaceholderExpander
{
    private static readonly Regex DynamicTokenRegex = new(
        @"\{(global|daily|rulevar|var|last|step)\.([A-Za-z0-9_.\-]+)\}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string Expand(string? template, AutomationContext context, string ruleName)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        var app = context.ForegroundWindow?.ApplicationName
                  ?? context.TriggerWindow?.ApplicationName
                  ?? string.Empty;
        var proc = context.ForegroundWindow?.ProcessName
                   ?? context.TriggerProcessName
                   ?? context.TriggerWindow?.ProcessName
                   ?? string.Empty;
        var tab = context.ForegroundWindow?.WindowTitle
                  ?? context.TriggerWindow?.WindowTitle
                  ?? string.Empty;
        var tabId = context.ForegroundWindow?.ResolvedTabUniqueId
                    ?? context.TriggerWindow?.ResolvedTabUniqueId
                    ?? TabIdentityService.ComputeTabUniqueId(proc, tab);

        var result = template
            .Replace("{app}", app, StringComparison.OrdinalIgnoreCase)
            .Replace("{process}", proc, StringComparison.OrdinalIgnoreCase)
            .Replace("{tab}", tab, StringComparison.OrdinalIgnoreCase)
            .Replace("{tab_id}", tabId, StringComparison.OrdinalIgnoreCase)
            .Replace("{time}", context.NowLocal.ToString("HH:mm:ss"), StringComparison.OrdinalIgnoreCase)
            .Replace("{date}", context.NowLocal.ToString("dd/MM/yyyy"), StringComparison.OrdinalIgnoreCase)
            .Replace("{active_min}", ((int)Math.Round(context.DailyActiveDuration.TotalMinutes)).ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{idle_sec}", ((int)Math.Round(context.IdleDuration.TotalSeconds)).ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{rule}", ruleName, StringComparison.OrdinalIgnoreCase)
            .Replace("{profile}", context.ActiveContextProfileName ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{wifi_ssid}", context.CurrentWifiSsid ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{file_path}", context.TriggerFilePath ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{usb_drive}", context.TriggerDriveLetter ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{clipboard}", context.ClipboardPreview ?? string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("{step_status}", context.LastStepStatus.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{step_error}", context.LastStepError ?? string.Empty, StringComparison.OrdinalIgnoreCase);

        if (!result.Contains('{'))
        {
            return result;
        }

        var varSnapshot = context.VariableService?.GetSnapshot(context.CurrentRuleId);

        result = DynamicTokenRegex.Replace(result, match =>
        {
            var ns = match.Groups[1].Value.ToLowerInvariant();
            var key = match.Groups[2].Value;

            if (ns == "last")
            {
                return context.LastOutputs.TryGetValue(key, out var lastVal) ? lastVal : string.Empty;
            }

            if (ns == "step")
            {
                int dotIdx = key.IndexOf('.');
                if (dotIdx > 0 && dotIdx < key.Length - 1)
                {
                    var stepId = key[..dotIdx];
                    var outputKey = key[(dotIdx + 1)..];
                    if (context.StepOutputs.TryGetValue(stepId, out var stepDict) &&
                        stepDict.TryGetValue(outputKey, out var stepVal))
                    {
                        return stepVal;
                    }
                }
                return string.Empty;
            }

            if (varSnapshot is not null && varSnapshot.TryGetValue($"{ns}.{key}", out var varVal))
            {
                return varVal;
            }

            return string.Empty;
        });

        return result;
    }
}
