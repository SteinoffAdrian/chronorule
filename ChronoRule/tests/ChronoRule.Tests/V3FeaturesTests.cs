using ChronoRule.Core.Automation;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V3FeaturesTests
{
    private sealed class FakeStartupService : IStartupService
    {
        public bool Enabled { get; set; }
        public bool IsStartupEnabled() => Enabled;
        public void SetStartupEnabled(bool enabled) => Enabled = enabled;
    }

    [Fact]
    public void LocalizationManager_ProvidesLabelsForAllV3EnumsInAllLanguages()
    {
        var prev = LocalizationManager.CurrentLanguage;
        try
        {
            foreach (var lang in Enum.GetValues<AppLanguage>())
            {
                LocalizationManager.SetLanguage(lang);

                AssertAllEnumValuesLocalized<AccentPreset>();
                AssertAllEnumValuesLocalized<UiDensity>();
                AssertAllEnumValuesLocalized<CornerStyle>();
                AssertAllEnumValuesLocalized<BorderContrastMode>();
                AssertAllEnumValuesLocalized<FontScaleMode>();
                AssertAllEnumValuesLocalized<TitleMatchMode>();
                AssertAllEnumValuesLocalized<ConditionMatchMode>();
                AssertAllEnumValuesLocalized<StyleProfile>();
                AssertAllEnumValuesLocalized<TriggerType>();
                AssertAllEnumValuesLocalized<ConditionType>();
                AssertAllEnumValuesLocalized<ActionType>();
            }
        }
        finally
        {
            LocalizationManager.SetLanguage(prev);
        }
    }

    private static void AssertAllEnumValuesLocalized<TEnum>() where TEnum : struct, Enum
    {
        foreach (var value in Enum.GetValues<TEnum>())
        {
            var expectedPrefix = $"Enum_{typeof(TEnum).Name}_";
            var label = LocalizationManager.GetEnumLabel(value);
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.DoesNotContain(expectedPrefix, label, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("#FFFFFF", "#F1F5F9")]
    [InlineData("#0F172A", "#1E293B")]
    [InlineData("#38BDF8", "#60A5FA")]
    [InlineData("#FDE047", "#FFFFFF")]
    public void ContrastHelper_DetectsSimilarColorsAndFlipsToHighContrast(string bgHex, string fgHex)
    {
        Assert.True(ContrastHelper.AreColorsTooSimilar(bgHex, fgHex));

        var resolved = ContrastHelper.ResolveContrastingForegroundHex(bgHex, fgHex);
        var ratio = ContrastHelper.GetContrastRatio(bgHex, resolved);

        Assert.True(ratio >= 4.5, $"Se esperaba contraste >= 4.5 entre {bgHex} y {resolved}, pero fue {ratio:F2}.");
        Assert.NotEqual(fgHex.ToUpperInvariant(), resolved.ToUpperInvariant());
    }

    [Fact]
    public void ContrastHelper_PreservesPreferredForegroundWhenContrastIsAlreadyStrong()
    {
        var resolvedDark = ContrastHelper.ResolveContrastingForegroundHex("#0B1120", "#F8FAFC");
        var resolvedLight = ContrastHelper.ResolveContrastingForegroundHex("#FFFFFF", "#0F172A");

        Assert.Equal("#F8FAFC", resolvedDark);
        Assert.Equal("#0F172A", resolvedLight);
    }

    [Fact]
    public void TabIdentityService_ProducesDeterministicNormalizedIds()
    {
        var baseId = TabIdentityService.ComputeTabUniqueId("chrome.exe", "Jira - Sprint 42 - Google Chrome");
        var notifiedId = TabIdentityService.ComputeTabUniqueId("chrome", "(3) Jira - Sprint 42   - Google Chrome");
        var unsavedId = TabIdentityService.ComputeTabUniqueId("CHROME", "● Jira - Sprint 42 - Google Chrome");

        Assert.StartsWith("TAB-CHROME-", baseId);
        Assert.Equal(baseId, notifiedId);
        Assert.Equal(baseId, unsavedId);

        var procOnlyId = TabIdentityService.ComputeTabUniqueId("code.exe", null);
        Assert.StartsWith("APP-CODE-", procOnlyId);

        var idleId = TabIdentityService.ComputeTabUniqueId("__idle__", string.Empty);
        Assert.Equal("SYS-IDLE-0000", idleId);
    }

    [Fact]
    public void TextMatchHelper_SupportsAllTitleAndTabIdMatchModes()
    {
        const string process = "msedge";
        const string title = "(2) GitHub Pull Requests - Microsoft Edge";
        var tabId = TabIdentityService.ComputeTabUniqueId(process, title);

        Assert.True(TextMatchHelper.IsMatch(title, tabId, "Pull Requests", TitleMatchMode.Contains));
        Assert.True(TextMatchHelper.IsMatch(title, tabId, "GitHub Pull Requests - Microsoft Edge", TitleMatchMode.Exact));
        Assert.True(TextMatchHelper.IsMatch(title, tabId, "(2) GitHub", TitleMatchMode.StartsWith));
        Assert.True(TextMatchHelper.IsMatch(title, tabId, "Microsoft Edge", TitleMatchMode.EndsWith));
        Assert.True(TextMatchHelper.IsMatch(title, tabId, @"Pull\s+Requests", TitleMatchMode.Regex));
        Assert.True(TextMatchHelper.IsMatch(title, tabId, tabId, TitleMatchMode.TabId));

        Assert.False(TextMatchHelper.IsMatch(title, tabId, "TAB-MSEDGE-000000", TitleMatchMode.TabId));
        Assert.False(TextMatchHelper.IsMatch(title, tabId, "[invalid(regex", TitleMatchMode.Regex));
    }

    [Fact]
    public void PlaceholderExpander_SubstitutesAllDynamicContextVariables()
    {
        var context = new AutomationContext
        {
            NowLocal = new DateTime(2026, 11, 24, 15, 30, 45),
            ForegroundWindow = new ForegroundWindowInfo
            {
                ProcessName = "code",
                ApplicationName = "Visual Studio Code",
                WindowTitle = "AutomationEngine.cs - ChronoRule"
            },
            DailyActiveDuration = TimeSpan.FromMinutes(135),
            IdleDuration = TimeSpan.FromSeconds(12)
        };

        var expanded = PlaceholderExpander.Expand(
            "[{date} {time}] {rule}: {app} ({process}) | {tab} => {tab_id} | {active_min}m / idle {idle_sec}s",
            context,
            "Regla Foco");

        var expectedTabId = context.ForegroundWindow.ResolvedTabUniqueId;
        Assert.Equal(
            $"[24/11/2026 15:30:45] Regla Foco: Visual Studio Code (code) | AutomationEngine.cs - ChronoRule => {expectedTabId} | 135m / idle 12s",
            expanded);
    }

    [Fact]
    public void ConditionEvaluator_SupportsAllAndAnyModesPlusV3TabAndActivityConditions()
    {
        var evaluator = new ConditionEvaluator();
        var activeTabId = TabIdentityService.ComputeTabUniqueId("chrome", "YouTube - Music");

        var context = new AutomationContext
        {
            NowLocal = new DateTime(2026, 11, 24, 14, 0, 0),
            ForegroundWindow = new ForegroundWindowInfo
            {
                ProcessName = "chrome",
                ApplicationName = "Google Chrome",
                WindowTitle = "YouTube - Music",
                TabUniqueId = activeTabId
            },
            RunningProcesses = new[] { "chrome", "code" },
            OpenWindows = new[]
            {
                new OpenWindowInfo
                {
                    ProcessName = "notion",
                    ApplicationName = "Notion",
                    WindowTitle = "Roadmap Q4",
                    TabUniqueId = TabIdentityService.ComputeTabUniqueId("notion", "Roadmap Q4")
                }
            },
            DailyActiveDuration = TimeSpan.FromMinutes(90)
        };

        var anyRule = new AutomationRule
        {
            Name = "Any Test",
            ConditionMatchMode = ConditionMatchMode.Any,
            Conditions = new List<ConditionConfig>
            {
                new() { Type = ConditionType.ApplicationRunning, TargetProcessName = "spotify" },
                new() { Type = ConditionType.TabUniqueIdActive, TargetTabId = activeTabId }
            }
        };
        Assert.True(evaluator.EvaluateAll(anyRule, context, out _));

        var allRuleFailing = new AutomationRule
        {
            Name = "All Test",
            ConditionMatchMode = ConditionMatchMode.All,
            Conditions = new List<ConditionConfig>
            {
                new() { Type = ConditionType.WindowTitleMatches, TargetWindowTitle = "YouTube", TitleMatchMode = TitleMatchMode.Contains },
                new() { Type = ConditionType.ApplicationRunning, TargetProcessName = "spotify" }
            }
        };
        Assert.False(evaluator.EvaluateAll(allRuleFailing, context, out var failReason));
        Assert.False(string.IsNullOrWhiteSpace(failReason));

        var v3ConditionsRule = new AutomationRule
        {
            Name = "V3 Conditions",
            ConditionMatchMode = ConditionMatchMode.All,
            Conditions = new List<ConditionConfig>
            {
                new() { Type = ConditionType.AnyProcessRunning, TargetProcessName = "slack, code, teams" },
                new() { Type = ConditionType.DailyActiveMinutes, MinimumMinutes = 60, ExpectedMatchAtLeast = true },
                new() { Type = ConditionType.DailyActiveMinutes, MinimumMinutes = 120, ExpectedMatchAtLeast = false },
                new() { Type = ConditionType.TabOpenAnywhere, TargetWindowTitle = "Roadmap", TitleMatchMode = TitleMatchMode.Contains }
            }
        };
        Assert.True(evaluator.EvaluateAll(v3ConditionsRule, context, out _));
    }

    [Fact]
    public void SecurityGuard_ValidatesV3TriggersActionsAndBlocksSelfRecursionOrProtectedClose()
    {
        var guard = new SecurityGuard();
        var ruleId = Guid.NewGuid();
        var otherRuleId = Guid.NewGuid();

        var validTabRule = new AutomationRule
        {
            Id = ruleId,
            Name = "Tab Guard",
            Trigger = new TriggerConfig
            {
                Type = TriggerType.TabFocused,
                TargetWindowTitle = "YouTube",
                TitleMatchMode = TitleMatchMode.Contains
            },
            Actions = new List<ActionConfig>
            {
                new()
                {
                    Type = ActionType.MinimizeWindow,
                    TargetWindowTitle = "YouTube",
                    TitleMatchMode = TitleMatchMode.Contains
                },
                new()
                {
                    Type = ActionType.TriggerRule,
                    TargetRuleId = otherRuleId,
                    TargetRuleName = "Secondary Rule"
                }
            }
        };
        Assert.True(guard.ValidateRule(validTabRule).IsValid);

        var selfTriggerAction = new ActionConfig
        {
            Type = ActionType.TriggerRule,
            TargetRuleId = ruleId,
            TargetRuleName = "Self"
        };
        Assert.False(guard.ValidateActionDefinition(selfTriggerAction, allowCustomCommands: false, ownerRuleId: ruleId).IsValid);

        var protectedCloseWindow = new ActionConfig
        {
            Type = ActionType.CloseWindowByTitle,
            ExecutablePathOrProcess = "explorer.exe",
            TargetWindowTitle = "Archivos"
        };
        Assert.False(guard.ValidateActionDefinition(protectedCloseWindow, allowCustomCommands: false).IsValid);
    }

    [Fact]
    public async Task SettingsService_DefaultsToDarkModeAndNormalizesV3StyleOptions()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV3Tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var prevLang = LocalizationManager.CurrentLanguage;

        try
        {
            var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
            var service = new SettingsService(new FakeStartupService(), logger, tempDir);
            await service.LoadAsync();

            Assert.Equal(ThemeMode.Dark, service.Current.ThemeMode);
            Assert.Equal(AppLanguage.SpanishArgentina, service.Current.Language);

            var custom = new AppSettings
            {
                ThemeMode = ThemeMode.Light,
                StyleProfile = StyleProfile.CyberNeon,
                AccentPreset = AccentPreset.Custom,
                CustomAccentHex = "not-a-hex",
                UiDensity = (UiDensity)99,
                CornerStyle = CornerStyle.Sharp,
                BorderContrast = BorderContrastMode.HighContrast,
                FontScale = FontScaleMode.Large,
                MaxAutomationRecursionDepth = 50
            };

            await service.SaveAsync(custom);
            Assert.Equal("#6366F1", service.Current.CustomAccentHex);
            Assert.Equal(UiDensity.Normal, service.Current.UiDensity);
            Assert.Equal(CornerStyle.Sharp, service.Current.CornerStyle);
            Assert.Equal(BorderContrastMode.HighContrast, service.Current.BorderContrast);
            Assert.Equal(FontScaleMode.Large, service.Current.FontScale);
            Assert.Equal(10, service.Current.MaxAutomationRecursionDepth);

            var reset = await service.ResetToDefaultsAsync();
            Assert.Equal(ThemeMode.Dark, reset.ThemeMode);
            Assert.Equal(StyleProfile.ModernVibrant, reset.StyleProfile);
            Assert.Equal(AccentPreset.ProfileDefault, reset.AccentPreset);
        }
        finally
        {
            LocalizationManager.SetLanguage(prevLang);
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
