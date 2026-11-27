using System.Globalization;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public enum RuleTemplateKind
{
    BreakReminder = 0,
    StudyMode = 1,
    WelcomeBack = 2,
    NightWindDown = 3,
    TabFocusGuard = 4,
    DailyMilestoneLog = 5,
    // v4 Part 4: Categorized gallery expansion (12 additional templates = 18 total)
    ExamPomodoroLock = 6,
    CampusStudyNotes = 7,
    RepoWorkspaceLaunch = 8,
    BuildFinishSoundAlert = 9,
    DeepWorkFlowBranch = 10,
    CallStartMuteFocus = 11,
    RemoteShiftStart = 12,
    VisualBreak2020 = 13,
    DownloadsAutoOrganizer = 14,
    DailyFolderWorkspace = 15,
    WorkdayShutdownCheck = 16,
    BatterySaverProfileSwitch = 17
}

public static class RuleTemplateFactory
{
    public static IReadOnlyList<RuleTemplateDefinition> GetGalleryDefinitions()
    {
        return new[]
        {
            // 1. Student
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.StudyMode),
                Category = RuleTemplateCategory.Student,
                TitleKey = "Tpl_Study_Name",
                DescriptionKey = "Tpl_Study_Desc",
                PreviewKey = "TplPrev_StudyMode",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "process", LabelKey = "TplParam_Process", DefaultValue = "obsidian", CurrentValue = "obsidian", ValueHint = "obsidian / anki / code" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.ExamPomodoroLock),
                Category = RuleTemplateCategory.Student,
                TitleKey = "Tpl_ExamPomodoro_Name",
                DescriptionKey = "Tpl_ExamPomodoro_Desc",
                PreviewKey = "TplPrev_ExamPomodoro",
                RiskLevel = ConfirmationRiskLevel.Elevated,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "domains", LabelKey = "TplParam_Domains", DefaultValue = "youtube.com, tiktok.com", CurrentValue = "youtube.com, tiktok.com", ValueHint = "dominios.com" },
                    new RuleTemplateParameter { Key = "minutes", LabelKey = "TplParam_DurationMin", DefaultValue = "45", CurrentValue = "45", ValueHint = "1-240" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.CampusStudyNotes),
                Category = RuleTemplateCategory.Student,
                TitleKey = "Tpl_CampusNotes_Name",
                DescriptionKey = "Tpl_CampusNotes_Desc",
                PreviewKey = "TplPrev_CampusNotes",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "title", LabelKey = "TplParam_WindowTitle", DefaultValue = "Campus Virtual", CurrentValue = "Campus Virtual", ValueHint = "Texto de pestaña" },
                    new RuleTemplateParameter { Key = "file", LabelKey = "TplParam_NoteFile", DefaultValue = "bitacora-estudio.txt", CurrentValue = "bitacora-estudio.txt" }
                }
            },

            // 2. Developer
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.RepoWorkspaceLaunch),
                Category = RuleTemplateCategory.Developer,
                TitleKey = "Tpl_RepoWorkspace_Name",
                DescriptionKey = "Tpl_RepoWorkspace_Desc",
                PreviewKey = "TplPrev_RepoWorkspace",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "process", LabelKey = "TplParam_Process", DefaultValue = "code", CurrentValue = "code" },
                    new RuleTemplateParameter { Key = "delay", LabelKey = "TplParam_Minutes", DefaultValue = "25", CurrentValue = "25" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.BuildFinishSoundAlert),
                Category = RuleTemplateCategory.Developer,
                TitleKey = "Tpl_BuildAlert_Name",
                DescriptionKey = "Tpl_BuildAlert_Desc",
                PreviewKey = "TplPrev_BuildAlert",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "title", LabelKey = "TplParam_WindowTitle", DefaultValue = "Build succeeded", CurrentValue = "Build succeeded" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.DeepWorkFlowBranch),
                Category = RuleTemplateCategory.Developer,
                TitleKey = "Tpl_DeepWorkBranch_Name",
                DescriptionKey = "Tpl_DeepWorkBranch_Desc",
                PreviewKey = "TplPrev_DeepWorkBranch",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "process", LabelKey = "TplParam_Process", DefaultValue = "devenv", CurrentValue = "devenv" }
                }
            },

            // 3. Remote Work
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.CallStartMuteFocus),
                Category = RuleTemplateCategory.RemoteWork,
                TitleKey = "Tpl_CallMute_Name",
                DescriptionKey = "Tpl_CallMute_Desc",
                PreviewKey = "TplPrev_CallMute",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "volume", LabelKey = "TplParam_VolumePercent", DefaultValue = "65", CurrentValue = "65" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.RemoteShiftStart),
                Category = RuleTemplateCategory.RemoteWork,
                TitleKey = "Tpl_RemoteStart_Name",
                DescriptionKey = "Tpl_RemoteStart_Desc",
                PreviewKey = "TplPrev_RemoteStart",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "time", LabelKey = "TplParam_Time", DefaultValue = "09:00", CurrentValue = "09:00", ValueHint = "HH:mm" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.WelcomeBack),
                Category = RuleTemplateCategory.RemoteWork,
                TitleKey = "Tpl_Resume_Name",
                DescriptionKey = "Tpl_Resume_Desc",
                PreviewKey = "TplPrev_WelcomeBack",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "minutes", LabelKey = "TplParam_IdleMinutes", DefaultValue = "15", CurrentValue = "15" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.TabFocusGuard),
                Category = RuleTemplateCategory.RemoteWork,
                TitleKey = "Tpl_TabGuard_Name",
                DescriptionKey = "Tpl_TabGuard_Desc",
                PreviewKey = "TplPrev_TabFocusGuard",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "title", LabelKey = "TplParam_WindowTitle", DefaultValue = "YouTube", CurrentValue = "YouTube" }
                }
            },

            // 4. Eye Health
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.BreakReminder),
                Category = RuleTemplateCategory.EyeHealth,
                TitleKey = "Tpl_Break_Name",
                DescriptionKey = "Tpl_Break_Desc",
                PreviewKey = "TplPrev_BreakReminder",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "minutes", LabelKey = "TplParam_Minutes", DefaultValue = "50", CurrentValue = "50" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.VisualBreak2020),
                Category = RuleTemplateCategory.EyeHealth,
                TitleKey = "Tpl_Visual2020_Name",
                DescriptionKey = "Tpl_Visual2020_Desc",
                PreviewKey = "TplPrev_Visual2020",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "interval", LabelKey = "TplParam_IntervalMin", DefaultValue = "20", CurrentValue = "20" }
                }
            },

            // 5. File Organization
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.DownloadsAutoOrganizer),
                Category = RuleTemplateCategory.FileOrganization,
                TitleKey = "Tpl_DownloadsOrg_Name",
                DescriptionKey = "Tpl_DownloadsOrg_Desc",
                PreviewKey = "TplPrev_DownloadsOrg",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "folder", LabelKey = "TplParam_FolderPath", DefaultValue = @"%USERPROFILE%\Downloads", CurrentValue = @"%USERPROFILE%\Downloads" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.DailyFolderWorkspace),
                Category = RuleTemplateCategory.FileOrganization,
                TitleKey = "Tpl_DailyFolder_Name",
                DescriptionKey = "Tpl_DailyFolder_Desc",
                PreviewKey = "TplPrev_DailyFolder",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "folder", LabelKey = "TplParam_FolderPath", DefaultValue = @"%USERPROFILE%\Documents\ChronoRuleDaily", CurrentValue = @"%USERPROFILE%\Documents\ChronoRuleDaily" },
                    new RuleTemplateParameter { Key = "time", LabelKey = "TplParam_Time", DefaultValue = "08:30", CurrentValue = "08:30" }
                }
            },

            // 6. End of Day
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.NightWindDown),
                Category = RuleTemplateCategory.EndOfDay,
                TitleKey = "Tpl_Night_Name",
                DescriptionKey = "Tpl_Night_Desc",
                PreviewKey = "TplPrev_NightWindDown",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "time", LabelKey = "TplParam_Time", DefaultValue = "23:00", CurrentValue = "23:00" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.DailyMilestoneLog),
                Category = RuleTemplateCategory.EndOfDay,
                TitleKey = "Tpl_Milestone_Name",
                DescriptionKey = "Tpl_Milestone_Desc",
                PreviewKey = "TplPrev_DailyMilestone",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "minutes", LabelKey = "TplParam_Minutes", DefaultValue = "120", CurrentValue = "120" }
                }
            },
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.WorkdayShutdownCheck),
                Category = RuleTemplateCategory.EndOfDay,
                TitleKey = "Tpl_WorkdayEnd_Name",
                DescriptionKey = "Tpl_WorkdayEnd_Desc",
                PreviewKey = "TplPrev_WorkdayEnd",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "time", LabelKey = "TplParam_Time", DefaultValue = "19:00", CurrentValue = "19:00" }
                }
            },

            // 7. Power & Network
            new RuleTemplateDefinition
            {
                KindKey = nameof(RuleTemplateKind.BatterySaverProfileSwitch),
                Category = RuleTemplateCategory.PowerAndNetwork,
                TitleKey = "Tpl_BatterySaver_Name",
                DescriptionKey = "Tpl_BatterySaver_Desc",
                PreviewKey = "TplPrev_BatterySaver",
                RiskLevel = ConfirmationRiskLevel.Normal,
                Parameters =
                {
                    new RuleTemplateParameter { Key = "battery", LabelKey = "TplParam_BatteryPercent", DefaultValue = "25", CurrentValue = "25" },
                    new RuleTemplateParameter { Key = "brightness", LabelKey = "TplParam_BrightnessPercent", DefaultValue = "40", CurrentValue = "40" }
                }
            }
        };
    }

    public static AutomationRule Create(RuleTemplateKind kind)
    {
        return Create(kind, null);
    }

    public static AutomationRule Create(RuleTemplateKind kind, IReadOnlyDictionary<string, string>? parameters)
    {
        string Param(string key, string fallback)
        {
            if (parameters is not null && parameters.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
            {
                return val.Trim();
            }
            return fallback;
        }

        int ParamInt(string key, int fallback, int min, int max)
        {
            if (parameters is not null &&
                parameters.TryGetValue(key, out var raw) &&
                int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
            {
                return Math.Clamp(parsed, min, max);
            }
            return fallback;
        }

        TimeSpan ParamTime(string key, TimeSpan fallback)
        {
            if (parameters is not null &&
                parameters.TryGetValue(key, out var raw) &&
                (TimeSpan.TryParseExact(raw.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out var parsed) ||
                 TimeSpan.TryParse(raw.Trim(), CultureInfo.InvariantCulture, out parsed)))
            {
                return parsed;
            }
            return fallback;
        }

        return kind switch
        {
            RuleTemplateKind.BreakReminder => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_Break_Name"),
                Description = LocalizationManager.Get("Tpl_Break_Desc"),
                IsEnabled = true,
                CooldownSeconds = 1800,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.ContinuousActivityReached,
                    ThresholdMinutes = ParamInt("minutes", 50, 5, 480)
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_Break_Title"),
                        NotificationMessage = LocalizationManager.Get("Tpl_Break_Msg")
                    }
                }
            },

            RuleTemplateKind.StudyMode => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_Study_Name"),
                Description = LocalizationManager.Get("Tpl_Study_Desc"),
                IsEnabled = true,
                CooldownSeconds = 120,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.ApplicationStarted,
                    TargetProcessName = Param("process", "code")
                },
                Conditions =
                {
                    new ConditionConfig
                    {
                        Type = ConditionType.DaysOfWeek,
                        DaysOfWeek =
                        {
                            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday,
                            DayOfWeek.Thursday, DayOfWeek.Friday
                        }
                    }
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_Study_Title"),
                        NotificationMessage = LocalizationManager.Get("Tpl_Study_Msg")
                    }
                }
            },

            RuleTemplateKind.WelcomeBack => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_Resume_Name"),
                Description = LocalizationManager.Get("Tpl_Resume_Desc"),
                IsEnabled = true,
                CooldownSeconds = 60,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.ActivityResumed,
                    MinimumIdleMinutesForResume = ParamInt("minutes", 15, 1, 240)
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_Resume_Title"),
                        NotificationMessage = LocalizationManager.Get("Tpl_Resume_Msg")
                    }
                }
            },

            RuleTemplateKind.NightWindDown => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_Night_Name"),
                Description = LocalizationManager.Get("Tpl_Night_Desc"),
                IsEnabled = true,
                CooldownSeconds = 60,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.Schedule,
                    Recurrence = ScheduleRecurrence.Daily,
                    ScheduleTime = ParamTime("time", new TimeSpan(23, 0, 0))
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_Night_Title"),
                        NotificationMessage = LocalizationManager.Get("Tpl_Night_Msg")
                    }
                }
            },

            RuleTemplateKind.TabFocusGuard => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_TabGuard_Name"),
                Description = LocalizationManager.Get("Tpl_TabGuard_Desc"),
                IsEnabled = true,
                CooldownSeconds = 180,
                ConditionMatchMode = ConditionMatchMode.All,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.TabFocused,
                    TargetWindowTitle = Param("title", "YouTube"),
                    TitleMatchMode = TitleMatchMode.Contains
                },
                Conditions =
                {
                    new ConditionConfig
                    {
                        Type = ConditionType.TimeRange,
                        StartTime = new TimeSpan(9, 0, 0),
                        EndTime = new TimeSpan(18, 0, 0)
                    }
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_TabGuard_Title"),
                        NotificationMessage = LocalizationManager.Get("Tpl_TabGuard_Msg")
                    },
                    new ActionConfig
                    {
                        Order = 1,
                        Type = ActionType.MinimizeWindow,
                        TargetWindowTitle = Param("title", "YouTube"),
                        TitleMatchMode = TitleMatchMode.Contains
                    }
                }
            },

            RuleTemplateKind.DailyMilestoneLog => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_Milestone_Name"),
                Description = LocalizationManager.Get("Tpl_Milestone_Desc"),
                IsEnabled = true,
                CooldownSeconds = 3600,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.DailyActiveReached,
                    ThresholdMinutes = ParamInt("minutes", 120, 5, 1440)
                },
                Actions =
                {
                    new ActionConfig { Order = 0, Type = ActionType.PlaySystemSound },
                    new ActionConfig
                    {
                        Order = 1,
                        Type = ActionType.WriteNoteToFile,
                        NoteFileName = "logros-diarios.txt",
                        NoteContent = LocalizationManager.Get("Tpl_Milestone_Note")
                    },
                    new ActionConfig
                    {
                        Order = 2,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_Milestone_Title"),
                        NotificationMessage = LocalizationManager.Get("Tpl_Milestone_Msg")
                    }
                }
            },

            RuleTemplateKind.ExamPomodoroLock => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_ExamPomodoro_Name"),
                Description = LocalizationManager.Get("Tpl_ExamPomodoro_Desc"),
                IsEnabled = false,
                CooldownSeconds = 600,
                Trigger = new TriggerConfig { Type = TriggerType.ManualOnly },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.SetFocusAssistMode,
                        FocusAssistEnable = true
                    },
                    new ActionConfig
                    {
                        Order = 1,
                        Type = ActionType.BlockSiteTemporarily,
                        BlockedDomains = Param("domains", "youtube.com, tiktok.com"),
                        BlockDurationMinutes = ParamInt("minutes", 45, 1, 240),
                        NetworkBlockAction = NetworkBlockAction.Block
                    },
                    new ActionConfig
                    {
                        Order = 2,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_ExamPomodoro_Name"),
                        NotificationMessage = LocalizationManager.Get("Tpl_ExamPomodoro_Msg")
                    }
                }
            },

            RuleTemplateKind.CampusStudyNotes => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_CampusNotes_Name"),
                Description = LocalizationManager.Get("Tpl_CampusNotes_Desc"),
                IsEnabled = true,
                CooldownSeconds = 300,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.TabFocused,
                    TargetWindowTitle = Param("title", "Campus Virtual"),
                    TitleMatchMode = TitleMatchMode.Contains
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.WriteNoteToFile,
                        NoteFileName = Param("file", "bitacora-estudio.txt"),
                        NoteContent = LocalizationManager.Get("Tpl_CampusNotes_Entry")
                    }
                }
            },

            RuleTemplateKind.RepoWorkspaceLaunch => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_RepoWorkspace_Name"),
                Description = LocalizationManager.Get("Tpl_RepoWorkspace_Desc"),
                IsEnabled = true,
                CooldownSeconds = 180,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.ApplicationStarted,
                    TargetProcessName = Param("process", "code")
                },
                FlowSteps =
                {
                    new FlowStep
                    {
                        Id = "step_prof",
                        StepType = FlowStepType.Action,
                        Action = new ActionConfig
                        {
                            Order = 0,
                            Type = ActionType.SwitchContextProfile,
                            TargetContextProfileName = "Trabajo / Deep Work"
                        }
                    },
                    new FlowStep
                    {
                        Id = "step_inc",
                        StepType = FlowStepType.Action,
                        Action = new ActionConfig
                        {
                            Order = 1,
                            Type = ActionType.IncrementCounter,
                            VariableScope = VariableScope.Daily,
                            VariableKey = "dev_launches",
                            VariableDataType = VariableDataType.Number,
                            VariableValue = "1"
                        }
                    },
                    new FlowStep
                    {
                        Id = "step_msg",
                        StepType = FlowStepType.Action,
                        Action = new ActionConfig
                        {
                            Order = 2,
                            Type = ActionType.ShowNotification,
                            NotificationTitle = LocalizationManager.Get("Tpl_RepoWorkspace_Name"),
                            NotificationMessage = LocalizationManager.Get("Tpl_RepoWorkspace_Msg")
                        }
                    }
                }
            },

            RuleTemplateKind.BuildFinishSoundAlert => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_BuildAlert_Name"),
                Description = LocalizationManager.Get("Tpl_BuildAlert_Desc"),
                IsEnabled = true,
                CooldownSeconds = 30,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.WindowTitleChanged,
                    TargetWindowTitle = Param("title", "Build succeeded"),
                    TitleMatchMode = TitleMatchMode.Contains
                },
                Actions =
                {
                    new ActionConfig { Order = 0, Type = ActionType.PlaySystemSound },
                    new ActionConfig
                    {
                        Order = 1,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_BuildAlert_Name"),
                        NotificationMessage = "{tab}"
                    }
                }
            },

            RuleTemplateKind.DeepWorkFlowBranch => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_DeepWorkBranch_Name"),
                Description = LocalizationManager.Get("Tpl_DeepWorkBranch_Desc"),
                IsEnabled = true,
                CooldownSeconds = 300,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.ApplicationFocused,
                    TargetProcessName = Param("process", "devenv")
                },
                FlowSteps =
                {
                    new FlowStep
                    {
                        Id = "if_battery",
                        StepType = FlowStepType.IfElse,
                        Label = "Branch Battery",
                        Conditions =
                        {
                            new ConditionConfig
                            {
                                Type = ConditionType.BatteryOrPowerState,
                                ExpectPluggedIn = true
                            }
                        },
                        ThenSteps =
                        {
                            new FlowStep
                            {
                                Id = "then_perf",
                                StepType = FlowStepType.Action,
                                Action = new ActionConfig { Type = ActionType.SetPowerPlan, PowerPlan = PowerPlanMode.HighPerformance }
                            }
                        },
                        ElseSteps =
                        {
                            new FlowStep
                            {
                                Id = "else_saver",
                                StepType = FlowStepType.Action,
                                Action = new ActionConfig { Type = ActionType.SetPowerPlan, PowerPlan = PowerPlanMode.PowerSaver }
                            }
                        }
                    }
                },
                FinallyActions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.IncrementCounter,
                        VariableScope = VariableScope.Daily,
                        VariableKey = "focus_switches",
                        VariableDataType = VariableDataType.Number,
                        VariableValue = "1"
                    }
                }
            },

            RuleTemplateKind.CallStartMuteFocus => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_CallMute_Name"),
                Description = LocalizationManager.Get("Tpl_CallMute_Desc"),
                IsEnabled = true,
                CooldownSeconds = 120,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.CameraOrMicActiveChanged,
                    MediaKind = MediaDeviceKind.Any,
                    MediaExpectActive = true
                },
                Actions =
                {
                    new ActionConfig { Order = 0, Type = ActionType.SetFocusAssistMode, FocusAssistEnable = true },
                    new ActionConfig { Order = 1, Type = ActionType.SetSystemVolume, VolumePercent = ParamInt("volume", 65, 0, 100) }
                }
            },

            RuleTemplateKind.RemoteShiftStart => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_RemoteStart_Name"),
                Description = LocalizationManager.Get("Tpl_RemoteStart_Desc"),
                IsEnabled = true,
                CooldownSeconds = 3600,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.Schedule,
                    Recurrence = ScheduleRecurrence.Weekdays,
                    ScheduleTime = ParamTime("time", new TimeSpan(9, 0, 0))
                },
                Actions =
                {
                    new ActionConfig { Order = 0, Type = ActionType.SwitchContextProfile, TargetContextProfileName = "Trabajo / Deep Work" },
                    new ActionConfig { Order = 1, Type = ActionType.ArrangeWindowsGrid, WindowLayout = WindowLayoutPreset.LeftHalf },
                    new ActionConfig
                    {
                        Order = 2,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_RemoteStart_Name"),
                        NotificationMessage = LocalizationManager.Get("Tpl_RemoteStart_Msg")
                    }
                }
            },

            RuleTemplateKind.VisualBreak2020 => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_Visual2020_Name"),
                Description = LocalizationManager.Get("Tpl_Visual2020_Desc"),
                IsEnabled = true,
                CooldownSeconds = 60,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.PeriodicInterval,
                    IntervalMinutes = ParamInt("interval", 20, 5, 240)
                },
                Conditions =
                {
                    new ConditionConfig { Type = ConditionType.IdleState, ExpectedIsIdle = false }
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_Visual2020_Name"),
                        NotificationMessage = LocalizationManager.Get("Tpl_Visual2020_Msg")
                    }
                }
            },

            RuleTemplateKind.DownloadsAutoOrganizer => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_DownloadsOrg_Name"),
                Description = LocalizationManager.Get("Tpl_DownloadsOrg_Desc"),
                IsEnabled = false,
                CooldownSeconds = 30,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.WatchedFolderFileCreated,
                    WatchedFolderPath = Param("folder", @"%USERPROFILE%\Downloads"),
                    WatchedFileExtension = "*"
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.OrganizeFolderByRules,
                        FolderPath = Param("folder", @"%USERPROFILE%\Downloads")
                    }
                }
            },

            RuleTemplateKind.DailyFolderWorkspace => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_DailyFolder_Name"),
                Description = LocalizationManager.Get("Tpl_DailyFolder_Desc"),
                IsEnabled = true,
                CooldownSeconds = 3600,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.Schedule,
                    Recurrence = ScheduleRecurrence.Weekdays,
                    ScheduleTime = ParamTime("time", new TimeSpan(8, 30, 0))
                },
                Actions =
                {
                    new ActionConfig
                    {
                        Order = 0,
                        Type = ActionType.CreateDailyFolder,
                        FolderPath = Param("folder", @"%USERPROFILE%\Documents\ChronoRuleDaily")
                    },
                    new ActionConfig
                    {
                        Order = 1,
                        Type = ActionType.WriteDailyJournalTemplate,
                        NoteFileName = "diario.md",
                        NoteContent = LocalizationManager.Get("Tpl_DailyFolder_Journal")
                    }
                }
            },

            RuleTemplateKind.WorkdayShutdownCheck => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_WorkdayEnd_Name"),
                Description = LocalizationManager.Get("Tpl_WorkdayEnd_Desc"),
                IsEnabled = true,
                CooldownSeconds = 3600,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.Schedule,
                    Recurrence = ScheduleRecurrence.Weekdays,
                    ScheduleTime = ParamTime("time", new TimeSpan(19, 0, 0))
                },
                Actions =
                {
                    new ActionConfig { Order = 0, Type = ActionType.CopyDailyStatsToClipboard },
                    new ActionConfig
                    {
                        Order = 1,
                        Type = ActionType.ShowNotification,
                        NotificationTitle = LocalizationManager.Get("Tpl_WorkdayEnd_Name"),
                        NotificationMessage = LocalizationManager.Get("Tpl_WorkdayEnd_Msg")
                    }
                }
            },

            RuleTemplateKind.BatterySaverProfileSwitch => new AutomationRule
            {
                Name = LocalizationManager.Get("Tpl_BatterySaver_Name"),
                Description = LocalizationManager.Get("Tpl_BatterySaver_Desc"),
                IsEnabled = true,
                CooldownSeconds = 300,
                Trigger = new TriggerConfig
                {
                    Type = TriggerType.BatteryLowOrPowerChanged,
                    RequirePluggedIn = false,
                    BatteryPercentThreshold = ParamInt("battery", 25, 5, 95)
                },
                Actions =
                {
                    new ActionConfig { Order = 0, Type = ActionType.SetPowerPlan, PowerPlan = PowerPlanMode.PowerSaver },
                    new ActionConfig { Order = 1, Type = ActionType.SetScreenBrightness, BrightnessPercent = ParamInt("brightness", 40, 10, 100) },
                    new ActionConfig { Order = 2, Type = ActionType.SwitchContextProfile, TargetContextProfileName = "Modo Batería / Viaje" }
                }
            },

            _ => new AutomationRule { Name = LocalizationManager.Get("Auto_NewRuleDefaultName") }
        };
    }
}
