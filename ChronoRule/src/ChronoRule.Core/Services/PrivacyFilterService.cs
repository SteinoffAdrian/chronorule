using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class PrivacyFilterService
{
    public (string? PersistedTitle, string TabIdentifier) FilterForPersistence(
        string processName,
        string? rawTitle,
        AppSettings settings)
    {
        if (settings.IsGuestMode || settings.CountOnlyMode || !settings.CaptureWindowTitles)
        {
            return (null, TabIdentityService.ComputeTabUniqueId(processName, null));
        }

        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return (null, TabIdentityService.ComputeTabUniqueId(processName, null));
        }

        if (ShouldRedactTitle(processName, rawTitle, settings.PrivacyTitleExclusionRules))
        {
            return (null, TabIdentityService.ComputeTabUniqueId(processName, null));
        }

        var tabId = TabIdentityService.ComputeTabUniqueId(processName, rawTitle);
        var storedTitle = settings.EncryptWindowTitles
            ? DataProtectionHelper.ProtectTitle(rawTitle)
            : rawTitle;

        return (storedTitle, tabId);
    }

    public string? UnprotectForDisplay(string? storedTitle)
    {
        return DataProtectionHelper.UnprotectTitle(storedTitle);
    }

    public static bool ShouldRedactTitle(string processName, string? windowTitle, string? exclusionRulesText)
    {
        if (string.IsNullOrWhiteSpace(exclusionRulesText))
        {
            return false;
        }

        var normalizedProc = SecurityGuard.NormalizeProcessName(processName ?? string.Empty);
        var tokens = exclusionRulesText
            .Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var rawToken in tokens)
        {
            var token = rawToken.Trim();
            if (string.IsNullOrEmpty(token))
            {
                continue;
            }

            if (token.StartsWith("app:", StringComparison.OrdinalIgnoreCase))
            {
                var procTarget = SecurityGuard.NormalizeProcessName(token[4..]);
                if (!string.IsNullOrEmpty(procTarget) &&
                    string.Equals(normalizedProc, procTarget, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                continue;
            }

            if (!string.IsNullOrEmpty(normalizedProc) &&
                string.Equals(normalizedProc, SecurityGuard.NormalizeProcessName(token), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(windowTitle) &&
                windowTitle.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
