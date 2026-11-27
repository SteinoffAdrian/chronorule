using ChronoRule.Core.Automation;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V4Part6Tests
{
    [Theory]
    [InlineData(AppLanguage.SpanishArgentina)]
    [InlineData(AppLanguage.SpanishNeutral)]
    [InlineData(AppLanguage.English)]
    [InlineData(AppLanguage.Portuguese)]
    public void BuildNarrative_GeneratesLocalizedPlainTextAcrossAllLanguages(AppLanguage language)
    {
        var previous = LocalizationManager.CurrentLanguage;
        try
        {
            LocalizationManager.SetLanguage(language);

            var rule = new AutomationRule
            {
                Name = "Focus Guard",
                IsEnabled = true,
                Priority = 80,
                CooldownSeconds = 120,
                StopOnActionError = true,
                ConditionMatchMode = ConditionMatchMode.Any,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.Schedule,
                    Recurrence = ScheduleRecurrence.Weekdays,
                    ScheduleTime = new TimeSpan(9, 0, 0)
                },
                Conditions =
                {
                    new ConditionConfig
                    {
                        Type = ConditionType.ForegroundProcess,
                        ExpectedValue = "code"
                    }
                },
                FlowSteps =
                {
                    new FlowStep
                    {
                        StepType = FlowStepType.IfElse,
                        Conditions =
                        {
                            new ConditionConfig
                            {
                                Type = ConditionType.IsPluggedIn
                            }
                        },
                        ThenSteps =
                        {
                            new FlowStep
                            {
                                StepType = FlowStepType.Action,
                                RetryCount = 1,
                                Action = new ActionConfig
                                {
                                    Type = ActionType.ShowNotification,
                                    NotificationTitle = "ChronoRule",
                                    NotificationMessage = "Focus block started"
                                }
                            }
                        },
                        ElseSteps =
                        {
                            new FlowStep
                            {
                                StepType = FlowStepType.Action,
                                Action = new ActionConfig
                                {
                                    Type = ActionType.SetFocusAssistMode,
                                    FocusAssistEnable = true
                                }
                            }
                        }
                    }
                },
                FinallyActions =
                {
                    new ActionConfig
                    {
                        Type = ActionType.PlaySystemSound
                    }
                }
            };

            var report = RuleNarrativeBuilder.BuildNarrative(rule);

            Assert.Equal("Focus Guard", report.RuleTitle);
            Assert.False(string.IsNullOrWhiteSpace(report.TriggerSentence));
            Assert.False(string.IsNullOrWhiteSpace(report.ConditionsSentence));
            Assert.NotEmpty(report.StepSentences);
            Assert.False(string.IsNullOrWhiteSpace(report.FinallySentence));
            Assert.Contains("09:00", report.TriggerSentence);
            Assert.Contains("ChronoRule", report.FullPlainText);
            Assert.DoesNotContain("Narr_", report.FullPlainText);
        }
        finally
        {
            LocalizationManager.SetLanguage(previous);
        }
    }

    [Fact]
    public void BuildLiveValidation_FlagsSelfCycleAndInvalidTriggerTargets()
    {
        var securityGuard = new SecurityGuard();
        var rule = new AutomationRule
        {
            Name = "Broken Cycle Rule",
            Trigger = new TriggerConfig
            {
                Type = TriggerType.ApplicationStarted,
                TargetProcessName = string.Empty
            },
            Actions =
            {
                new ActionConfig
                {
                    Order = 0,
                    Type = ActionType.ShowNotification,
                    NotificationTitle = "Alert",
                    NotificationMessage = "Body"
                }
            }
        };
        rule.Actions.Add(new ActionConfig
        {
            Order = 1,
            Type = ActionType.TriggerRule,
            TargetRuleId = rule.Id
        });

        var validation = RuleNarrativeBuilder.BuildLiveValidation(rule, new[] { rule }, securityGuard);

        Assert.False(validation.IsValid);
        Assert.True(validation.HasCycleRisk);
        Assert.True(validation.HasErrors);
        Assert.NotEmpty(validation.Issues);
    }

    [Fact]
    public void BuildLiveValidation_DetectsElevatedRiskWhenCustomCommandUsed()
    {
        var securityGuard = new SecurityGuard();
        var rule = new AutomationRule
        {
            Name = "Command Rule",
            Trigger = new TriggerConfig
            {
                Type = TriggerType.ManualOnly
            },
            Actions =
            {
                new ActionConfig
                {
                    Order = 0,
                    Type = ActionType.CustomCommand,
                    CommandText = "echo ok"
                }
            }
        };

        var validation = RuleNarrativeBuilder.BuildLiveValidation(rule, Array.Empty<AutomationRule>(), securityGuard);

        Assert.True(validation.IsValid);
        Assert.NotEqual(ConfirmationRiskLevel.Normal, validation.HighestRiskLevel);
    }

    [Fact]
    public void ScheduleHelper_SupportsWeekdaysAndWeekendsRecurrence()
    {
        var weekdaysTrigger = new TriggerConfig
        {
            Type = TriggerType.Schedule,
            Recurrence = ScheduleRecurrence.Weekdays,
            ScheduleTime = new TimeSpan(9, 30, 0)
        };

        // Friday 10:00 -> next weekday execution should be Monday 09:30
        var fridayLateMorning = new DateTime(2026, 11, 20, 10, 0, 0, DateTimeKind.Local);
        var nextWeekdayUtc = ScheduleHelper.CalculateNextExecutionUtc(weekdaysTrigger, fridayLateMorning);
        Assert.NotNull(nextWeekdayUtc);
        var nextWeekdayLocal = nextWeekdayUtc!.Value.ToLocalTime();
        Assert.Equal(DayOfWeek.Monday, nextWeekdayLocal.DayOfWeek);
        Assert.Equal(new TimeSpan(9, 30, 0), nextWeekdayLocal.TimeOfDay);

        Assert.True(ScheduleHelper.ShouldFireThisMinute(
            weekdaysTrigger,
            new DateTime(2026, 11, 23, 9, 30, 0, DateTimeKind.Local),
            null));
        Assert.False(ScheduleHelper.ShouldFireThisMinute(
            weekdaysTrigger,
            new DateTime(2026, 11, 21, 9, 30, 0, DateTimeKind.Local),
            null));

        var weekendsTrigger = new TriggerConfig
        {
            Type = TriggerType.Schedule,
            Recurrence = ScheduleRecurrence.Weekends,
            ScheduleTime = new TimeSpan(11, 0, 0)
        };

        var wednesday = new DateTime(2026, 11, 18, 12, 0, 0, DateTimeKind.Local);
        var nextWeekendUtc = ScheduleHelper.CalculateNextExecutionUtc(weekendsTrigger, wednesday);
        Assert.NotNull(nextWeekendUtc);
        Assert.Equal(DayOfWeek.Saturday, nextWeekendUtc!.Value.ToLocalTime().DayOfWeek);
        Assert.False(ScheduleHelper.ShouldFireThisMinute(
            weekendsTrigger,
            new DateTime(2026, 11, 18, 11, 0, 0, DateTimeKind.Local),
            null));
        Assert.True(ScheduleHelper.ShouldFireThisMinute(
            weekendsTrigger,
            new DateTime(2026, 11, 21, 11, 0, 0, DateTimeKind.Local),
            null));
    }

    [Fact]
    public void TriggerConfig_SummaryHandlesManualOnlyWeekdaysAndWeekends()
    {
        var previous = LocalizationManager.CurrentLanguage;
        try
        {
            LocalizationManager.SetLanguage(AppLanguage.English);

            var manualSummary = new TriggerConfig { Type = TriggerType.ManualOnly }.Summary;
            Assert.False(string.IsNullOrWhiteSpace(manualSummary));
            Assert.DoesNotContain("Sum_Trig_", manualSummary);

            var weekdaysSummary = new TriggerConfig
            {
                Type = TriggerType.Schedule,
                Recurrence = ScheduleRecurrence.Weekdays,
                ScheduleTime = new TimeSpan(8, 15, 0)
            }.Summary;
            Assert.Contains("08:15", weekdaysSummary);
            Assert.DoesNotContain("Sum_Trig_", weekdaysSummary);

            var weekendsSummary = new TriggerConfig
            {
                Type = TriggerType.Schedule,
                Recurrence = ScheduleRecurrence.Weekends,
                ScheduleTime = new TimeSpan(10, 45, 0)
            }.Summary;
            Assert.Contains("10:45", weekendsSummary);
            Assert.DoesNotContain("Sum_Trig_", weekendsSummary);
        }
        finally
        {
            LocalizationManager.SetLanguage(previous);
        }
    }

    [Fact]
    public void AllGalleryTemplates_PassSecurityGuardAndGenerateNarratives()
    {
        var securityGuard = new SecurityGuard();
        var gallery = RuleTemplateFactory.GetGalleryDefinitions();

        Assert.Equal(18, gallery.Count);

        foreach (var def in gallery)
        {
            var kind = Enum.Parse<RuleTemplateKind>(def.KindKey, ignoreCase: true);
            var paramValues = def.Parameters.ToDictionary(
                p => p.Key,
                p => string.IsNullOrWhiteSpace(p.CurrentValue) ? p.DefaultValue : p.CurrentValue);

            var rule = RuleTemplateFactory.Create(kind, paramValues);
            var validation = securityGuard.ValidateRule(rule);
            var narrative = RuleNarrativeBuilder.BuildNarrative(rule);

            Assert.True(validation.IsValid, $"Template {def.KindKey} failed SecurityGuard: {validation.ErrorMessage}");
            Assert.NotEmpty(narrative.StepSentences);
            Assert.DoesNotContain("Narr_", narrative.FullPlainText);
        }
    }

    [Fact]
    public void AppSettings_Clone_PreservesReducedMotionAndOnboardingFlags()
    {
        var settings = new AppSettings
        {
            RespectSystemReducedMotion = false,
            HasCompletedOnboarding = true
        };

        var cloned = settings.Clone();

        Assert.False(cloned.RespectSystemReducedMotion);
        Assert.True(cloned.HasCompletedOnboarding);
    }

    [Fact]
    public void LocalizationManager_HasAllFourLanguagesInSyncWithoutMissingPart6Keys()
    {
        var requiredKeys = new[]
        {
            "Sum_Trig_Weekdays",
            "Sum_Trig_Weekends",
            "Sum_Trig_Manual",
            "Enum_ScheduleRecurrence_Weekdays",
            "Enum_ScheduleRecurrence_Weekends",
            "Enum_TriggerType_ManualOnly",
            "Narr_UntitledRule",
            "Narr_ValReadyOk",
            "Wiz_Title",
            "Wiz_ApplyBtn",
            "Set_RespectReducedMotion",
            "Set_ReopenOnboardingBtn",
            "Empty_DashboardRulesTitle",
            "Empty_ActivityTitle",
            "Empty_StatsTitle",
            "Empty_AutomationsTitle",
            "Empty_HistoryTitle"
        };

        foreach (var lang in Enum.GetValues<AppLanguage>())
        {
            var previous = LocalizationManager.CurrentLanguage;
            try
            {
                LocalizationManager.SetLanguage(lang);
                foreach (var key in requiredKeys)
                {
                    var value = LocalizationManager.Get(key);
                    Assert.False(string.IsNullOrWhiteSpace(value), $"Empty value for {key} in {lang}");
                    Assert.NotEqual(key, value);
                }
            }
            finally
            {
                LocalizationManager.SetLanguage(previous);
            }
        }
    }
}
