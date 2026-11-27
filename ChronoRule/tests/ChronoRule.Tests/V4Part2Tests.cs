using ChronoRule.Core.Automation;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V4Part2Tests
{
    private sealed class FakeStartupService : IStartupService
    {
        public bool IsStartupEnabled() => false;
        public void SetStartupEnabled(bool enabled) { }
    }

    private sealed class FakeWindowDetector : IWindowDetector
    {
        public ForegroundWindowInfo? CurrentWindow { get; set; }
        public HashSet<string> Running { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public List<OpenWindowInfo> Windows { get; set; } = new();

        public ForegroundWindowInfo? GetForegroundWindowInfo() => CurrentWindow;
        public IReadOnlyCollection<string> GetRunningProcessNames() => Running;
        public bool IsProcessRunning(string processName) => Running.Contains(processName);
        public IReadOnlyList<OpenWindowInfo> GetOpenWindows() => Windows;
    }

    private sealed class FakeWindowControlService : IWindowControlService
    {
        public List<string> Operations { get; } = new();
        public bool MinimizedState { get; set; }

        public bool FocusWindow(nint windowHandle) { Operations.Add($"Focus:{windowHandle}"); return true; }
        public bool MinimizeWindow(nint windowHandle) { MinimizedState = true; Operations.Add($"Min:{windowHandle}"); return true; }
        public bool MaximizeWindow(nint windowHandle) { Operations.Add($"Max:{windowHandle}"); return true; }
        public bool RestoreWindow(nint windowHandle) { MinimizedState = false; Operations.Add($"Restore:{windowHandle}"); return true; }
        public bool IsWindowMinimized(nint windowHandle) => MinimizedState;
        public bool CloseWindow(nint windowHandle) { Operations.Add($"Close:{windowHandle}"); return true; }
    }

    private sealed class FakeClipboardService : IClipboardService
    {
        public string CurrentText { get; set; } = "original-clipboard";

        public void SetText(string text) => CurrentText = text;
        public bool TrySetText(string text) { CurrentText = text; return true; }
        public string? TryGetText() => CurrentText;
    }

    private sealed class FakeIdleDetector : IIdleDetector
    {
        public TimeSpan IdleDuration { get; set; } = TimeSpan.Zero;
        public TimeSpan GetIdleDuration() => IdleDuration;
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<(string Title, string Message)> Notifications { get; } = new();
        public void ShowNotification(string title, string message) => Notifications.Add((title, message));
    }

    private sealed class FakeConfirmationService : IConfirmationService
    {
        public bool Result { get; set; } = true;
        public Task<bool> ConfirmAsync(string title, string message, ConfirmationRiskLevel riskLevel) => Task.FromResult(Result);
    }

    private sealed class FakeMonitorService : IActivityMonitorService
    {
        public bool IsRunning => true;
        public bool IsUserIdle => false;
        public bool IsGuestMode => false;
        public bool IsEventHookActive => true;
        public bool IsOnBattery => false;
        public double LastTickLatencyMs => 0.5;
        public double AverageTickLatencyMs => 0.5;
        public ForegroundWindowInfo? CurrentForegroundWindow { get; set; }
        public ActivitySession? CurrentActiveSession => null;
        public TimeSpan CurrentContinuousActivity => TimeSpan.FromMinutes(10);

        public event EventHandler<bool>? MonitoringStateChanged { add { } remove { } }
        public event EventHandler<bool>? GuestModeChanged { add { } remove { } }
        public event EventHandler<ActivityStateChangedEventArgs>? ActivityUpdated { add { } remove { } }
        public event EventHandler<ForegroundWindowInfo>? ForegroundApplicationChanged { add { } remove { } }
        public event EventHandler<ForegroundWindowInfo>? WindowTitleChanged { add { } remove { } }
        public event EventHandler<ProcessLifecycleEventArgs>? ProcessLifecycleChanged { add { } remove { } }
        public event EventHandler<IdleTransitionEventArgs>? IdleStateChanged { add { } remove { } }
        public event EventHandler<TimeSpan>? ContinuousActivityTick { add { } remove { } }

        public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public Task SetGuestModeAsync(bool enabled, CancellationToken ct = default) => Task.CompletedTask;
        public void Dispose() { }
    }

    private static async Task<(
        string TempDir,
        SqliteConnectionFactory Factory,
        AppLogger Logger,
        SettingsService Settings,
        RuleRepository RuleRepo,
        ExecutionLogRepository LogRepo,
        VariableRepository VarRepo,
        VariableService VarService,
        SecurityGuard Guard,
        FakeNotificationService Notifications,
        FakeClipboardService Clipboard,
        UndoService UndoService,
        AutomationEngine Engine)> CreateHarnessAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4P2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
        var factory = new SqliteConnectionFactory(Path.Combine(tempDir, "chronorule.db"));
        await new DatabaseInitializer(factory, logger).InitializeAsync();

        var settings = new SettingsService(new FakeStartupService(), logger, tempDir);
        await settings.LoadAsync();
        settings.Current.StorageDirectory = tempDir;

        var ruleRepo = new RuleRepository(factory);
        var logRepo = new ExecutionLogRepository(factory);
        var varRepo = new VariableRepository(factory);
        var varService = new VariableService(varRepo, logger);
        await varService.InitializeAsync();

        var guard = new SecurityGuard();
        var notifications = new FakeNotificationService();
        var clipboard = new FakeClipboardService();
        var windowDetector = new FakeWindowDetector();
        var windowControl = new FakeWindowControlService();
        var confirmation = new FakeConfirmationService();

        var undoService = new UndoService(windowControl, clipboard, varService, settings, guard, logger);
        var evaluator = new ConditionEvaluator();
        var executor = new ActionExecutor(settings, guard, notifications, confirmation, logger, windowDetector, windowControl, clipboard, varService);

        var engine = new AutomationEngine(
            ruleRepo,
            logRepo,
            new FakeMonitorService(),
            windowDetector,
            new FakeIdleDetector(),
            settings,
            guard,
            evaluator,
            executor,
            logger,
            activityRepository: null,
            variableService: varService,
            undoService: undoService);

        return (tempDir, factory, logger, settings, ruleRepo, logRepo, varRepo, varService, guard, notifications, clipboard, undoService, engine);
    }

    [Fact]
    public async Task VariableService_PersistsAcrossRestarts_ResetsStaleDailyState_AndExpandsPlaceholders()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var ruleId = Guid.NewGuid();
            await h.VarService.SetAsync(VariableScope.Global, "mode", VariableDataType.Text, "focus");
            await h.VarService.MutateAsync(VariableScope.Global, "sessions", VariableDataType.Number, VariableOperation.Increment, "2");
            await h.VarService.SetAsync(VariableScope.Rule, "flag", VariableDataType.Boolean, "true", ruleId);

            // Seed a stale Daily variable from yesterday directly in SQLite to simulate midnight restart
            var staleDaily = new AutomationVariable
            {
                Id = AutomationVariable.BuildCompositeId(VariableScope.Daily, null, "breaks"),
                Scope = VariableScope.Daily,
                Key = "breaks",
                DataType = VariableDataType.Number,
                Value = "9",
                DayKey = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")
            };
            await h.VarRepo.UpsertAsync(staleDaily);

            // Re-create VariableService simulating app restart
            var restartedVarService = new VariableService(h.VarRepo, h.Logger);
            await restartedVarService.InitializeAsync();

            Assert.Equal("focus", await restartedVarService.TryGetValueAsync(VariableScope.Global, "mode"));
            Assert.Equal("2", await restartedVarService.TryGetValueAsync(VariableScope.Global, "sessions"));
            Assert.Equal("true", await restartedVarService.TryGetValueAsync(VariableScope.Rule, "flag", ruleId));
            // Yesterday's daily variable must be wiped at midnight rollover / startup
            Assert.Null(await restartedVarService.TryGetValueAsync(VariableScope.Daily, "breaks"));

            await restartedVarService.MutateAsync(VariableScope.Daily, "breaks", VariableDataType.Number, VariableOperation.Increment, "1");

            var ctx = new AutomationContext
            {
                CurrentRuleId = ruleId,
                VariableService = restartedVarService
            };
            ctx.RecordStepOutcome("stepA", new ActionExecutionOutcome(ExecutionStatus.Success, "OK", OutputData: new Dictionary<string, string>
            {
                ["note"] = "report-done"
            }));

            var expanded = PlaceholderExpander.Expand(
                "m={global.mode} d={daily.breaks} r={rulevar.flag} s={step.stepA.note} l={last.status}",
                ctx,
                "TestRule");
            Assert.Equal("m=focus d=1 r=true s=report-done l=Success", expanded);
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task AutomationEngine_ExecutesBranchingFlows_RetriesWithFallback_Finally_AndUndo()
    {
        var h = await CreateHarnessAsync();
        try
        {
            await h.VarService.SetAsync(VariableScope.Global, "env", VariableDataType.Text, "work");

            var rule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Complex Flow Rule",
                IsEnabled = true,
                CooldownSeconds = 0,
                Priority = 85,
                StopOnActionError = false,
                Trigger = new TriggerConfig { Type = TriggerType.SystemStartup },
                FlowSteps = new List<FlowStep>
                {
                    // Branch 1: If global.env == work -> increment counter then run fallback-protected step
                    new()
                    {
                        Id = "check_env",
                        StepType = FlowStepType.IfElse,
                        Label = "Check work env",
                        Conditions = new List<ConditionConfig>
                        {
                            new()
                            {
                                Type = ConditionType.VariableMatches,
                                VariableScope = VariableScope.Global,
                                VariableKey = "env",
                                VariableOperator = VariableCompareOperator.Equals,
                                VariableExpectedValue = "work"
                            }
                        },
                        ThenSteps = new List<FlowStep>
                        {
                            new()
                            {
                                Id = "set_msg",
                                StepType = FlowStepType.Action,
                                Action = new ActionConfig
                                {
                                    StepId = "set_msg",
                                    Type = ActionType.CopyToClipboard,
                                    ClipboardText = "Clipboard-{global.env}"
                                }
                            }
                        },
                        ElseSteps = new List<FlowStep>
                        {
                            new()
                            {
                                Id = "else_noop",
                                StepType = FlowStepType.Action,
                                Action = new ActionConfig { Type = ActionType.PlaySystemSound }
                            }
                        }
                    },
                    // Step with guaranteed failure -> Fallback action ("try B")
                    new()
                    {
                        Id = "fail_with_fallback",
                        StepType = FlowStepType.Action,
                        RetryCount = 1,
                        RetryDelaySeconds = 1,
                        UseExponentialBackoff = false,
                        Action = new ActionConfig
                        {
                            StepId = "fail_with_fallback",
                            Type = ActionType.CustomCommand,
                            CommandText = "echo blocked"
                        },
                        FallbackAction = new ActionConfig
                        {
                            StepId = "fallback_notif",
                            Type = ActionType.ShowNotification,
                            NotificationTitle = "Fallback Used",
                            NotificationMessage = "Env={global.env} Prev={last.message}"
                        }
                    },
                    // Bounded LoopUntil (runs until global.loopCount >= 3)
                    new()
                    {
                        Id = "bounded_loop",
                        StepType = FlowStepType.LoopUntil,
                        MaxIterations = 5,
                        LoopIntervalSeconds = 0,
                        Conditions = new List<ConditionConfig>
                        {
                            new()
                            {
                                Type = ConditionType.VariableMatches,
                                VariableScope = VariableScope.Global,
                                VariableKey = "loopCount",
                                VariableOperator = VariableCompareOperator.GreaterThan,
                                VariableExpectedValue = "2"
                            }
                        },
                        ThenSteps = new List<FlowStep>
                        {
                            new()
                            {
                                Id = "inc_loop",
                                StepType = FlowStepType.Action,
                                Action = new ActionConfig
                                {
                                    Type = ActionType.IncrementCounter,
                                    VariableScope = VariableScope.Global,
                                    VariableKey = "loopCount",
                                    VariableValue = "1"
                                }
                            }
                        }
                    },
                    // Parallel + Join
                    new()
                    {
                        Id = "parallel_block",
                        StepType = FlowStepType.Parallel,
                        ParallelBranches = new List<List<FlowStep>>
                        {
                            new()
                            {
                                new()
                                {
                                    Id = "p1",
                                    StepType = FlowStepType.Action,
                                    Action = new ActionConfig
                                    {
                                        Type = ActionType.SetVariable,
                                        VariableScope = VariableScope.Daily,
                                        VariableKey = "p1_done",
                                        VariableOperation = VariableOperation.Set,
                                        VariableValue = "yes"
                                    }
                                }
                            },
                            new()
                            {
                                new()
                                {
                                    Id = "p2",
                                    StepType = FlowStepType.Action,
                                    Action = new ActionConfig
                                    {
                                        Type = ActionType.SetVariable,
                                        VariableScope = VariableScope.Daily,
                                        VariableKey = "p2_done",
                                        VariableOperation = VariableOperation.Set,
                                        VariableValue = "yes"
                                    }
                                }
                            }
                        }
                    }
                },
                FinallyActions = new List<ActionConfig>
                {
                    new()
                    {
                        StepId = "fin_flag",
                        Type = ActionType.SetVariable,
                        VariableScope = VariableScope.Global,
                        VariableKey = "finally_ran",
                        VariableOperation = VariableOperation.Set,
                        VariableValue = "true"
                    }
                }
            };

            await h.RuleRepo.SaveAsync(rule);
            var log = await h.Engine.ExecuteRuleManuallyAsync(rule.Id);

            Assert.Equal("Clipboard-work", h.Clipboard.CurrentText);
            Assert.Single(h.Notifications.Notifications);
            Assert.Equal("Fallback Used", h.Notifications.Notifications[0].Title);
            Assert.Equal("3", await h.VarService.TryGetValueAsync(VariableScope.Global, "loopCount"));
            Assert.Equal("yes", await h.VarService.TryGetValueAsync(VariableScope.Daily, "p1_done"));
            Assert.Equal("yes", await h.VarService.TryGetValueAsync(VariableScope.Daily, "p2_done"));
            Assert.Equal("true", await h.VarService.TryGetValueAsync(VariableScope.Global, "finally_ran"));

            // Verify rich persisted execution trace
            var savedLogs = await h.LogRepo.QueryAsync(rule.Id);
            Assert.Single(savedLogs);
            var persisted = savedLogs[0];
            Assert.True(persisted.HasUndoableActions);
            Assert.NotEmpty(persisted.ExecutionTrace);
            Assert.Contains(persisted.ExecutionTrace, s => s.BranchPath == "Finally");
            Assert.Contains(persisted.ExecutionTrace, s => s.BranchPath.Contains("Join"));
            Assert.Contains(persisted.ExecutionTrace, s => s.BranchPath.Contains("Fallback"));

            // Verify Undo reverts reversible actions recorded for this log
            Assert.True(h.UndoService.HasAvailableUndoActions);
            var undoResults = await h.UndoService.UndoForExecutionLogAsync(persisted.Id);
            Assert.NotEmpty(undoResults);
            Assert.All(undoResults, r => Assert.True(r.Success));
            Assert.Equal("original-clipboard", h.Clipboard.CurrentText);
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task SecurityGuard_And_Engine_EnforceCycles_QuietHours_RateLimits_Priorities_And_Panic()
    {
        var h = await CreateHarnessAsync();
        try
        {
            // 1. Cycle detection across chained TriggerRule actions
            var ruleAId = Guid.NewGuid();
            var ruleBId = Guid.NewGuid();

            var ruleA = new AutomationRule
            {
                Id = ruleAId,
                Name = "Rule A",
                Priority = 20,
                Actions = new List<ActionConfig> { new() { Type = ActionType.TriggerRule, TargetRuleId = ruleBId } }
            };
            var ruleB = new AutomationRule
            {
                Id = ruleBId,
                Name = "Rule B",
                Priority = 90,
                Actions = new List<ActionConfig> { new() { Type = ActionType.TriggerRule, TargetRuleId = ruleAId } }
            };

            var cycleCheck = h.Guard.ValidateRuleGraphCycles(ruleB, new[] { ruleA });
            Assert.False(cycleCheck.IsValid);

            // 2. Priority sorting in persistence
            await h.RuleRepo.SaveAsync(new AutomationRule { Id = ruleAId, Name = "Low Prio", Priority = 10, Actions = new() { new() { Type = ActionType.PlaySystemSound } } });
            await h.RuleRepo.SaveAsync(new AutomationRule { Id = ruleBId, Name = "High Prio", Priority = 95, Actions = new() { new() { Type = ActionType.PlaySystemSound } } });
            var ordered = await h.RuleRepo.GetAllAsync();
            Assert.Equal("High Prio", ordered[0].Name);

            // 3. Quiet Hours helper & notification/rule rate limits
            var quietSettings = new AppSettings { QuietHoursEnabled = true, QuietHoursStart = "22:00", QuietHoursEnd = "07:00" };
            Assert.True(SecurityGuard.IsInQuietHours(quietSettings, new DateTime(2026, 5, 1, 23, 30, 0)));
            Assert.False(SecurityGuard.IsInQuietHours(quietSettings, new DateTime(2026, 5, 1, 14, 0, 0)));

            var nowUtc = DateTime.UtcNow;
            Assert.True(h.Guard.TryAcquireNotificationSlot(1, nowUtc));
            Assert.False(h.Guard.TryAcquireNotificationSlot(1, nowUtc.AddSeconds(5)));

            // 4. Panic Pause blocks execution immediately and Resume clears it
            await h.Engine.TriggerPanicPauseAsync();
            Assert.True(h.Engine.IsPanicPaused);
            var blockedLog = await h.Engine.ExecuteRuleManuallyAsync(ruleBId);
            Assert.Equal(ExecutionStatus.Blocked, blockedLog.Status);

            await h.Engine.ResumeFromPanicAsync();
            Assert.False(h.Engine.IsPanicPaused);
            var okLog = await h.Engine.ExecuteRuleManuallyAsync(ruleBId);
            Assert.Equal(ExecutionStatus.Success, okLog.Status);
        }
        finally
        {
            h.Engine.Dispose();
            try { Directory.Delete(h.TempDir, recursive: true); } catch { }
        }
    }
}
