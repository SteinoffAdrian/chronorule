using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;
using ChronoRule.Core.Services;
using Xunit;

namespace ChronoRule.Tests;

public sealed class V4Part4Tests
{
    private sealed class FakeStartupService : IStartupService
    {
        public bool IsStartupEnabled() => false;
        public void SetStartupEnabled(bool enabled) { }
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<(string Title, string Message)> Notifications { get; } = new();
        public void ShowNotification(string title, string message) => Notifications.Add((title, message));
    }

    private sealed class FakeConfirmationService : IConfirmationService
    {
        public Task<bool> ConfirmAsync(string title, string message, ConfirmationRiskLevel riskLevel) =>
            Task.FromResult(true);
    }

    private sealed class FakeMonitorService : IActivityMonitorService
    {
        public bool IsRunning => true;
        public bool IsUserIdle => false;
        public bool IsGuestMode => false;
        public bool IsEventHookActive => true;
        public bool IsOnBattery => false;
        public double LastTickLatencyMs => 0.3;
        public double AverageTickLatencyMs => 0.3;
        public ForegroundWindowInfo? CurrentForegroundWindow { get; set; } = new()
        {
            ProcessName = "code",
            ApplicationName = "VS Code",
            WindowTitle = "Program.cs - ChronoRule"
        };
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

    private sealed class FakeAutomationEngine : IAutomationEngine
    {
        public bool IsRunning => true;
        public bool IsPanicPaused { get; private set; }
        public int ReloadCount { get; private set; }
        public int ManualExecCount { get; private set; }

        public event EventHandler<bool>? EngineStateChanged { add { } remove { } }
        public event EventHandler<bool>? PanicStateChanged { add { } remove { } }
        public event EventHandler<RuleExecutionLog>? RuleExecuted { add { } remove { } }

        public Task StartAsync(CancellationToken ct = default) => Task.CompletedTask;
        public Task StopAsync() => Task.CompletedTask;
        public Task ReloadRulesAsync(CancellationToken ct = default)
        {
            ReloadCount++;
            return Task.CompletedTask;
        }
        public Task TriggerPanicPauseAsync()
        {
            IsPanicPaused = true;
            return Task.CompletedTask;
        }
        public Task ResumeFromPanicAsync()
        {
            IsPanicPaused = false;
            return Task.CompletedTask;
        }
        public Task<RuleExecutionLog> ExecuteRuleManuallyAsync(Guid ruleId, CancellationToken ct = default)
        {
            ManualExecCount++;
            return Task.FromResult(new RuleExecutionLog
            {
                RuleId = ruleId,
                RuleName = "Manual",
                Status = ExecutionStatus.Success,
                ResultMessage = "Executed manually"
            });
        }
        public Task<int> TriggerPluginEventAsync(string pluginId, string componentId, IReadOnlyDictionary<string, string>? payload = null, CancellationToken ct = default) =>
            Task.FromResult(1);
        public void Dispose() { }
    }

    private static async Task<(
        string TempDir,
        SqliteConnectionFactory Factory,
        AppLogger Logger,
        SettingsService Settings,
        ActivityRepository ActivityRepo,
        RuleRepository RuleRepo,
        ContextProfileRepository ProfileRepo,
        VariableService VarService,
        ContextProfileService ProfileService,
        SecurityGuard Guard,
        FakeNotificationService Notifications,
        PluginService PluginService,
        RuleDiagnosticsService DiagnosticsService,
        RuleSimulatorService SimulatorService,
        NaturalLanguageRuleParser NlpParser,
        RulePackageService PackageService)> CreateHarnessAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "ChronoRuleV4P4_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        var logger = new AppLogger(Path.Combine(tempDir, "Logs"));
        var factory = new SqliteConnectionFactory(Path.Combine(tempDir, "chronorule.db"));
        await new DatabaseInitializer(factory, logger).InitializeAsync();

        var settings = new SettingsService(new FakeStartupService(), logger, tempDir);
        await settings.LoadAsync();
        settings.Current.StorageDirectory = tempDir;

        var activityRepo = new ActivityRepository(factory);
        var ruleRepo = new RuleRepository(factory);
        var profileRepo = new ContextProfileRepository(factory);
        var varRepo = new VariableRepository(factory);
        var varService = new VariableService(varRepo, logger);
        await varService.InitializeAsync();

        var profileService = new ContextProfileService(profileRepo, settings, logger);
        await profileService.InitializeAsync();

        var guard = new SecurityGuard();
        var notifications = new FakeNotificationService();
        var pluginService = new PluginService(factory, settings, guard, logger, notifications, varService);
        await pluginService.ReloadPluginsAsync();

        var evaluator = new ConditionEvaluator(pluginService);
        var diagnostics = new RuleDiagnosticsService(guard);
        var simulator = new RuleSimulatorService(activityRepo, evaluator, varService, profileService);
        var nlp = new NaturalLanguageRuleParser(settings, guard);
        var pkg = new RulePackageService(ruleRepo, profileRepo, guard, settings);

        return (tempDir, factory, logger, settings, activityRepo, ruleRepo, profileRepo, varService,
            profileService, guard, notifications, pluginService, diagnostics, simulator, nlp, pkg);
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    [Fact]
    public void TemplateFactory_Returns18TemplatesAcrossAll7Categories_AndSubstitutesParameters()
    {
        var defs = RuleTemplateFactory.GetGalleryDefinitions();
        Assert.Equal(18, defs.Count);

        var categories = defs.Select(d => d.Category).Distinct().ToHashSet();
        Assert.Equal(Enum.GetValues<RuleTemplateCategory>().Length, categories.Count);

        foreach (var def in defs)
        {
            Assert.True(Enum.TryParse<RuleTemplateKind>(def.KindKey, out var kind));
            var built = RuleTemplateFactory.Create(kind);
            Assert.False(string.IsNullOrWhiteSpace(built.Name));
        }

        var custom = RuleTemplateFactory.Create(RuleTemplateKind.ExamPomodoroLock, new Dictionary<string, string>
        {
            ["domains"] = "reddit.com, news.ycombinator.com",
            ["minutes"] = "35"
        });
        Assert.Contains(custom.Actions, a => a.Type == ActionType.BlockSiteTemporarily && a.BlockDurationMinutes == 35 && a.BlockedDomainsCsv.Contains("reddit.com"));

        var bat = RuleTemplateFactory.Create(RuleTemplateKind.BatterySaverProfileSwitch, new Dictionary<string, string>
        {
            ["battery"] = "18",
            ["brightness"] = "30"
        });
        Assert.Equal(18, bat.Trigger.BatteryPercentThreshold);
        Assert.Contains(bat.Actions, a => a.Type == ActionType.SetScreenBrightness && a.BrightnessPercent == 30);
    }

    [Fact]
    public void RuleDiagnostics_DetectsCycles_ImpossibleConditions_MissingTargets_AndConflicts()
    {
        var guard = new SecurityGuard();
        var diag = new RuleDiagnosticsService(guard);

        var ruleA = new AutomationRule
        {
            Id = Guid.NewGuid(),
            Name = "Rule A",
            IsEnabled = true,
            Trigger = new TriggerConfig { Type = TriggerType.ApplicationFocused, TargetProcessName = "code" },
            Actions = { new ActionConfig { Type = ActionType.SetSystemVolume, VolumePercent = 20 } }
        };
        var ruleB = new AutomationRule
        {
            Id = Guid.NewGuid(),
            Name = "Rule B",
            IsEnabled = true,
            Trigger = new TriggerConfig { Type = TriggerType.ApplicationFocused, TargetProcessName = "code" },
            Actions =
            {
                new ActionConfig { Type = ActionType.SetSystemVolume, VolumePercent = 85 },
                new ActionConfig { Type = ActionType.TriggerRule, TargetRuleId = ruleA.Id }
            }
        };
        ruleA.Actions.Add(new ActionConfig { Type = ActionType.TriggerRule, TargetRuleId = ruleB.Id });

        var ruleImpossible = new AutomationRule
        {
            Id = Guid.NewGuid(),
            Name = "Impossible Rule",
            IsEnabled = true,
            ConditionMatchMode = ConditionMatchMode.All,
            Trigger = new TriggerConfig { Type = TriggerType.WindowTitleChanged, TargetWindowTitle = "[unclosed-regex", TitleMatchMode = TitleMatchMode.Regex },
            Conditions =
            {
                new ConditionConfig { Type = ConditionType.IdleState, ExpectedIsIdle = true },
                new ConditionConfig { Type = ConditionType.IdleState, ExpectedIsIdle = false },
                new ConditionConfig { Type = ConditionType.BatteryOrPowerState, ExpectPluggedIn = true },
                new ConditionConfig { Type = ConditionType.BatteryOrPowerState, ExpectPluggedIn = false },
                new ConditionConfig { Type = ConditionType.DailyActiveMinutes, ExpectedMatchAtLeast = true, MinimumMinutes = 120 },
                new ConditionConfig { Type = ConditionType.DailyActiveMinutes, ExpectedMatchAtLeast = false, MinimumMinutes = 30 }
            },
            Actions =
            {
                new ActionConfig { Type = ActionType.TriggerRule, TargetRuleId = Guid.NewGuid() }
            }
        };

        var issues = diag.AnalyzeRuleSet(new[] { ruleA, ruleB, ruleImpossible });

        Assert.Contains(issues, i => i.Kind == RuleDiagnosticKind.CycleRisk && i.Severity == RuleDiagnosticSeverity.Critical);
        Assert.Contains(issues, i => i.Kind == RuleDiagnosticKind.Conflict);
        Assert.Contains(issues, i => i.Kind == RuleDiagnosticKind.MissingTarget && i.PrimaryRuleId == ruleImpossible.Id);
        Assert.True(issues.Count(i => i.Kind == RuleDiagnosticKind.ImpossibleCondition && i.PrimaryRuleId == ruleImpossible.Id) >= 3);
    }

    [Fact]
    public async Task RuleSimulator_EvaluatesHistoricalSessionsWithoutSideEffects()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var app = await h.ActivityRepo.UpsertApplicationAsync("code", "VS Code", @"C:\Apps\code.exe", 1);
            var now = DateTime.UtcNow.AddHours(-2);

            // 3 matching sessions spaced by 30s (cooldown = 600s should skip 2nd) and 1 outside condition
            await h.ActivityRepo.InsertSessionAsync(new ActivitySession
            {
                ApplicationId = app.Id,
                ProcessName = "code",
                WindowTitle = "ChronoRule - Workspace",
                StartTimeUtc = now,
                EndTimeUtc = now.AddMinutes(5),
                DurationSeconds = 300,
                State = SessionState.Active
            });
            await h.ActivityRepo.InsertSessionAsync(new ActivitySession
            {
                ApplicationId = app.Id,
                ProcessName = "code",
                WindowTitle = "ChronoRule - Notes",
                StartTimeUtc = now.AddSeconds(45),
                EndTimeUtc = now.AddMinutes(6),
                DurationSeconds = 315,
                State = SessionState.Active
            });
            await h.ActivityRepo.InsertSessionAsync(new ActivitySession
            {
                ApplicationId = app.Id,
                ProcessName = "code",
                WindowTitle = "Other Project",
                StartTimeUtc = now.AddHours(1),
                EndTimeUtc = now.AddHours(1).AddMinutes(10),
                DurationSeconds = 600,
                State = SessionState.Active
            });

            var rule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Code Focus Sim",
                IsEnabled = true,
                CooldownSeconds = 600,
                Trigger = new TriggerConfig { Type = TriggerType.ApplicationFocused, TargetProcessName = "code" },
                Conditions =
                {
                    new ConditionConfig { Type = ConditionType.WindowTitleMatches, TargetWindowTitle = "ChronoRule" }
                },
                Actions =
                {
                    new ActionConfig { Type = ActionType.ShowNotification, NotificationTitle = "Hola {app}", NotificationMessage = "{tab}" }
                }
            };

            var sim = await h.SimulatorService.SimulateRuleAsync(rule, lookbackDays: 7);

            Assert.Equal(3, sim.TotalTriggerMatches);
            Assert.Equal(1, sim.WouldExecuteCount);
            Assert.Equal(1, sim.SkippedByCooldownCount);
            Assert.Equal(1, sim.SkippedByConditionCount);
            Assert.Empty(h.Notifications.Notifications); // Pure dry-run: zero side effects
        }
        finally
        {
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task NaturalLanguageParser_And_DpapiAndEndpointGuards_WorkCorrectly()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var esResult = h.NlpParser.ParseOffline("Cuando abra code entre 09:00 y 18:00 activar modo no molestar y volumen al 35%");
            Assert.True(esResult.Success);
            Assert.False(esResult.DraftRule.IsEnabled);
            Assert.Equal(TriggerType.ApplicationStarted, esResult.DraftRule.Trigger.Type);
            Assert.Equal("code", esResult.DraftRule.Trigger.TargetProcessName);
            Assert.Contains(esResult.DraftRule.Conditions, c => c.Type == ConditionType.TimeRange);
            Assert.Contains(esResult.DraftRule.Actions, a => a.Type == ActionType.SetFocusAssistMode && a.FocusAssistEnable);
            Assert.Contains(esResult.DraftRule.Actions, a => a.Type == ActionType.SetSystemVolume && a.VolumePercent == 35);

            var branchResult = h.NlpParser.ParseOffline("Cada 30 minutos si está enchufado sino avisar con notificación y brillo 50%");
            Assert.True(branchResult.Success);
            Assert.False(branchResult.DraftRule.IsEnabled);
            Assert.Single(branchResult.DraftRule.FlowSteps);
            Assert.Equal(FlowStepType.IfElse, branchResult.DraftRule.FlowSteps[0].StepType);

            var empty = h.NlpParser.ParseOffline("   ");
            Assert.False(empty.Success);

            // DPAPI / Cross-platform secret protector round-trip
            var protectedSecret = DpapiSecretProtector.Protect("sk-test-secret-key-12345");
            Assert.DoesNotContain("sk-test-secret-key-12345", protectedSecret);
            Assert.Equal("sk-test-secret-key-12345", DpapiSecretProtector.Unprotect(protectedSecret));

            // External AI endpoint guard
            Assert.True(h.Guard.ValidateExternalAiEndpointUrl("https://generativelanguage.googleapis.com").IsValid);
            Assert.True(h.Guard.ValidateExternalAiEndpointUrl("http://localhost:11434/v1/chat/completions").IsValid);
            Assert.False(h.Guard.ValidateExternalAiEndpointUrl("http://api.openai.com/v1/chat/completions").IsValid);
            Assert.False(h.Guard.ValidateExternalAiEndpointUrl("https://192.168.1.10/api").IsValid);
        }
        finally
        {
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task RulePackageService_VerifiesChecksum_DetectsTampering_AndEnforcesSafetyOnImport()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var rule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "Pkg Test Rule",
                IsEnabled = true,
                Trigger = new TriggerConfig { Type = TriggerType.ManualOnly },
                Actions =
                {
                    new ActionConfig { Type = ActionType.CustomCommand, CommandText = "echo safe" },
                    new ActionConfig { Type = ActionType.OpenUrl, Url = "https://example.com" }
                }
            };

            var pkgPath = Path.Combine(h.TempDir, "test-rule.crpkg");
            var pkg = await h.PackageService.CreateRulePackageAsync(rule);
            await h.PackageService.ExportPackageAsync(pkg, pkgPath);

            var inspect = await h.PackageService.InspectPackageAsync(pkgPath);
            Assert.NotNull(inspect.Package);
            Assert.True(inspect.ChecksumValid);
            Assert.NotNull(inspect.Security);
            Assert.Equal(1, inspect.Security!.CustomCommandCount);
            Assert.Equal(1, inspect.Security.OpenUrlCount);

            // Import with AllowCustomCommands = false disables the rule safely
            h.Settings.Current.AllowCustomCommands = false;
            var importRes = await h.PackageService.ImportPackageAsync(pkgPath, overwriteExisting: false);
            Assert.True(importRes.Imported);
            Assert.True(importRes.CustomCommandsDisabledForSafety);

            var importedRules = await h.RuleRepo.GetAllAsync();
            Assert.Single(importedRules);
            Assert.False(importedRules[0].IsEnabled);

            // Tampering breaks SHA-256 checksum & blocks import
            var rawJson = await File.ReadAllTextAsync(pkgPath);
            await File.WriteAllTextAsync(pkgPath, rawJson.Replace("Pkg Test Rule", "Tampered Rule"));

            var tamperedInspect = await h.PackageService.InspectPackageAsync(pkgPath);
            Assert.False(tamperedInspect.ChecksumValid);

            var blockedImport = await h.PackageService.ImportPackageAsync(pkgPath, allowUnsafeOverride: false);
            Assert.False(blockedImport.Imported);
        }
        finally
        {
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task PluginService_RequiresApproval_ExecutesWhenApproved_AndAutoRevokesOnDiskChange()
    {
        var h = await CreateHarnessAsync();
        try
        {
            var samplePath = await h.PluginService.CreateSamplePluginManifestAsync();
            Assert.True(File.Exists(samplePath));

            var all = h.PluginService.GetAllPlugins();
            Assert.Single(all);
            var rec = all[0];
            Assert.Equal(PluginApprovalStatus.PendingApproval, rec.Status);
            Assert.Empty(h.PluginService.GetApprovedPlugins());

            var rule = new AutomationRule { Id = Guid.NewGuid(), Name = "Plugin Runner" };
            var pluginAction = new ActionConfig
            {
                Type = ActionType.PluginAction,
                PluginId = rec.Manifest.PluginId,
                PluginComponentId = "append_focus_mark",
                PluginParameters = { ["nota"] = "Sesión de prueba" }
            };

            // Blocked before approval
            var blocked = await h.PluginService.ExecutePluginActionAsync(
                pluginAction,
                rule,
                new Dictionary<string, string> { ["profile"] = "Trabajo", ["app"] = "code", ["param.nota"] = "Sesión de prueba" });
            Assert.False(blocked.Executed);
            Assert.Equal(ExecutionStatus.Blocked, blocked.Status);

            // Approve and verify execution succeeds
            await h.PluginService.ApprovePluginAsync(rec.Manifest.PluginId);
            Assert.Single(h.PluginService.GetApprovedPlugins());

            var ok = await h.PluginService.ExecutePluginActionAsync(
                pluginAction,
                rule,
                new Dictionary<string, string> { ["profile"] = "Trabajo", ["app"] = "code", ["param.nota"] = "Sesión de prueba" });
            Assert.True(ok.Executed);
            Assert.Equal(ExecutionStatus.Success, ok.Status);

            // Modify manifest file on disk -> must auto-revoke on reload
            var editedJson = (await File.ReadAllTextAsync(samplePath)).Replace("1.0.0", "1.0.1");
            await File.WriteAllTextAsync(samplePath, editedJson);
            await h.PluginService.ReloadPluginsAsync();

            var reloaded = h.PluginService.GetAllPlugins().Single();
            Assert.Equal(PluginApprovalStatus.RevokedByChange, reloaded.Status);
            Assert.Empty(h.PluginService.GetApprovedPlugins());
        }
        finally
        {
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task CliAndLocalApiServer_EnforceAuth_AndHandleCommandsSafely()
    {
        var h = await CreateHarnessAsync();
        var engine = new FakeAutomationEngine();
        var monitor = new FakeMonitorService();
        LocalApiServerService? api = null;

        try
        {
            var rule = new AutomationRule
            {
                Id = Guid.NewGuid(),
                Name = "CliTargetRule",
                IsEnabled = true,
                Trigger = new TriggerConfig { Type = TriggerType.ApplicationFocused, TargetProcessName = "code" },
                Actions = { new ActionConfig { Type = ActionType.ShowNotification, NotificationTitle = "Hi" } }
            };
            await h.RuleRepo.SaveAsync(rule);

            // CLI argument detection & execution
            Assert.True(CliCommandProcessor.IsCliInvocation(new[] { "status" }));
            Assert.True(CliCommandProcessor.IsCliInvocation(new[] { "--trigger", "CliTargetRule" }));
            Assert.False(CliCommandProcessor.IsCliInvocation(new[] { "--minimized" }));

            var cli = new CliCommandProcessor(h.RuleRepo, h.ProfileService, h.SimulatorService, h.PackageService, engine);
            var statusResp = await cli.ExecuteAsync(CliCommandProcessor.ParseArgs(new[] { "status" }));
            Assert.True(statusResp.Success);
            Assert.Contains("CliTargetRule", (await cli.ExecuteAsync(CliCommandProcessor.ParseArgs(new[] { "list-rules" }))).OutputText);

            var toggleResp = await cli.ExecuteAsync(CliCommandProcessor.ParseArgs(new[] { "toggle", rule.Id.ToString() }));
            Assert.True(toggleResp.Success);
            Assert.False((await h.RuleRepo.GetByIdAsync(rule.Id))!.IsEnabled);

            var trigResp = await cli.ExecuteAsync(CliCommandProcessor.ParseArgs(new[] { "trigger", "CliTargetRule" }));
            Assert.True(trigResp.Success);
            Assert.Equal(1, engine.ManualExecCount);

            var unknownResp = await cli.ExecuteAsync(CliCommandProcessor.ParseArgs(new[] { "does-not-exist" }));
            Assert.False(unknownResp.Success);
            Assert.NotEqual(0, unknownResp.ExitCode);

            // Local HTTP loopback API + Bearer Auth test
            int port = GetFreeTcpPort();
            var token = "test-secret-bearer-token-999";
            h.Settings.Current.LocalApiEnabled = true;
            h.Settings.Current.LocalApiPort = port;
            h.Settings.Current.LocalApiToken = token;

            api = new LocalApiServerService(h.RuleRepo, engine, h.SimulatorService, h.ProfileService, monitor, h.Logger);
            await api.ApplySettingsAsync(h.Settings.Current);

            Assert.True(api.IsListening);
            Assert.Equal(port, api.ActivePort);

            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };

            var unauth = await http.GetAsync("api/status");
            Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var okStatus = await http.GetAsync("api/status");
            Assert.Equal(HttpStatusCode.OK, okStatus.StatusCode);
            var statusJson = await okStatus.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(statusJson);
            Assert.Equal("code", doc.RootElement.GetProperty("currentApp").GetString());

            var toggleHttp = await http.PostAsync($"api/rules/{rule.Id}/toggle", null);
            Assert.Equal(HttpStatusCode.OK, toggleHttp.StatusCode);
            Assert.True((await h.RuleRepo.GetByIdAsync(rule.Id))!.IsEnabled);
        }
        finally
        {
            if (api is not null)
            {
                await api.StopAsync();
                api.Dispose();
            }
            try { Directory.Delete(h.TempDir, true); } catch { }
        }
    }

    [Fact]
    public void LocalizationDictionaries_HaveFullParityAndMatchingPlaceholdersAcrossAll4Languages()
    {
        var dicts = LocalizationManager.AllDictionaries;
        Assert.Equal(4, dicts.Count);

        var baseDict = dicts[AppLanguage.SpanishArgentina];
        foreach (var lang in new[] { AppLanguage.SpanishNeutral, AppLanguage.English, AppLanguage.Portuguese })
        {
            var other = dicts[lang];
            Assert.Equal(baseDict.Count, other.Count);

            foreach (var kv in baseDict)
            {
                Assert.True(other.TryGetValue(kv.Key, out var translated), $"Missing key '{kv.Key}' in {lang}");
                Assert.False(string.IsNullOrWhiteSpace(translated), $"Empty translation for '{kv.Key}' in {lang}");

                var basePlaceholders = Regex.Matches(kv.Value, @"\{\d+\}").Select(m => m.Value).Distinct().OrderBy(x => x).ToList();
                var otherPlaceholders = Regex.Matches(translated!, @"\{\d+\}").Select(m => m.Value).Distinct().OrderBy(x => x).ToList();
                Assert.Equal(basePlaceholders, otherPlaceholders);
            }
        }
    }
}
