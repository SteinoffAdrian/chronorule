using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ChronoRule.Core.Automation;
using ChronoRule.Core.Infrastructure;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;
using ChronoRule.Core.Persistence;

namespace ChronoRule.Core.Services;

public sealed class CliCommandProcessor
{
    public const string PipeName = "ChronoRule_IPC_v4";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly IRuleRepository _ruleRepository;
    private readonly IContextProfileService _profileService;
    private readonly IRuleSimulatorService _simulatorService;
    private readonly IRulePackageService _packageService;
    private readonly IAutomationEngine? _automationEngine;

    public CliCommandProcessor(
        IRuleRepository ruleRepository,
        IContextProfileService profileService,
        IRuleSimulatorService simulatorService,
        IRulePackageService packageService,
        IAutomationEngine? automationEngine = null)
    {
        _ruleRepository = ruleRepository;
        _profileService = profileService;
        _simulatorService = simulatorService;
        _packageService = packageService;
        _automationEngine = automationEngine;
    }

    public static bool IsCliInvocation(string[] args)
    {
        if (args.Length == 0) return false;
        var cmd = args[0].Trim().TrimStart('-').ToLowerInvariant();
        return cmd is "cli" or "status" or "list-rules" or "trigger" or "toggle" or "activate-profile"
            or "simulate" or "export-pkg" or "import-pkg" or "panic" or "resume-panic" or "trigger-plugin" or "help" or "?";
    }

    public static CliCommandRequest ParseArgs(string[] args)
    {
        var list = args.ToList();
        if (list.Count > 0 && string.Equals(list[0], "cli", StringComparison.OrdinalIgnoreCase))
        {
            list.RemoveAt(0);
        }

        if (list.Count == 0)
        {
            return new CliCommandRequest { Command = "help" };
        }

        return new CliCommandRequest
        {
            Command = list[0].Trim().TrimStart('-').ToLowerInvariant(),
            Arguments = list.Skip(1).ToList()
        };
    }

    public async Task<CliCommandResponse> ExecuteAsync(CliCommandRequest request, CancellationToken ct = default)
    {
        try
        {
            switch (request.Command.ToLowerInvariant())
            {
                case "status":
                {
                    var rules = await _ruleRepository.GetAllAsync(ct).ConfigureAwait(false);
                    var activeProfile = _profileService.ActiveProfile;
                    var payload = new
                    {
                        engineRunning = _automationEngine?.IsRunning ?? false,
                        panicPaused = _automationEngine?.IsPanicPaused ?? false,
                        activeProfile = activeProfile?.Name ?? "(none)",
                        totalRules = rules.Count,
                        enabledRules = rules.Count(r => r.IsEnabled)
                    };
                    return Ok(JsonSerializer.Serialize(payload, JsonOptions), JsonSerializer.Serialize(payload, JsonOptions));
                }

                case "list-rules":
                {
                    var rules = await _ruleRepository.GetAllAsync(ct).ConfigureAwait(false);
                    var sb = new StringBuilder();
                    foreach (var r in rules)
                    {
                        sb.AppendLine($"{r.Id}\t[{(r.IsEnabled ? "ON" : "OFF")}]\t{r.Name}\t({r.Trigger.Summary})");
                    }
                    return Ok(sb.Length == 0 ? "No rules configured." : sb.ToString().TrimEnd(),
                        JsonSerializer.Serialize(rules.Select(r => new { r.Id, r.Name, r.IsEnabled }), JsonOptions));
                }

                case "toggle":
                {
                    if (request.Arguments.Count == 0)
                    {
                        return Fail(2, "Usage: toggle <ruleId|name>");
                    }
                    var rule = await ResolveRuleAsync(request.Arguments[0], ct).ConfigureAwait(false);
                    if (rule is null) return Fail(3, $"Rule not found: {request.Arguments[0]}");
                    rule.IsEnabled = !rule.IsEnabled;
                    await _ruleRepository.SaveAsync(rule, ct).ConfigureAwait(false);
                    if (_automationEngine is not null)
                    {
                        await _automationEngine.ReloadRulesAsync(ct).ConfigureAwait(false);
                    }
                    return Ok($"Rule '{rule.Name}' is now {(rule.IsEnabled ? "ENABLED" : "DISABLED")}.");
                }

                case "trigger":
                {
                    if (request.Arguments.Count == 0)
                    {
                        return Fail(2, "Usage: trigger <ruleId|name>");
                    }
                    var rule = await ResolveRuleAsync(request.Arguments[0], ct).ConfigureAwait(false);
                    if (rule is null) return Fail(3, $"Rule not found: {request.Arguments[0]}");
                    if (_automationEngine is null)
                    {
                        return Fail(4, "ChronoRule GUI engine is not running. Start ChronoRule first to execute live triggers.");
                    }
                    var log = await _automationEngine.ExecuteRuleManuallyAsync(rule.Id, ct).ConfigureAwait(false);
                    return Ok($"Executed '{log.RuleName}' -> {log.Status}: {log.ResultMessage}");
                }

                case "activate-profile":
                {
                    if (request.Arguments.Count == 0)
                    {
                        return Fail(2, "Usage: activate-profile <profileId|name>");
                    }
                    var profiles = await _profileService.GetAllAsync(ct).ConfigureAwait(false);
                    var target = profiles.FirstOrDefault(p =>
                        (Guid.TryParse(request.Arguments[0], out var gid) && p.Id == gid) ||
                        string.Equals(p.Name, request.Arguments[0], StringComparison.OrdinalIgnoreCase));
                    if (target is null) return Fail(3, $"Profile not found: {request.Arguments[0]}");
                    await _profileService.SetActiveProfileAsync(target.Id, isAutomatic: false, reason: "CLI", ct: ct).ConfigureAwait(false);
                    return Ok($"Activated context profile: {target.Name}");
                }

                case "simulate":
                {
                    if (request.Arguments.Count == 0)
                    {
                        return Fail(2, "Usage: simulate <ruleId|name> [days]");
                    }
                    var rule = await ResolveRuleAsync(request.Arguments[0], ct).ConfigureAwait(false);
                    if (rule is null) return Fail(3, $"Rule not found: {request.Arguments[0]}");
                    int days = request.Arguments.Count > 1 && int.TryParse(request.Arguments[1], out int d) ? Math.Clamp(d, 1, 90) : 14;
                    var sim = await _simulatorService.SimulateRuleAsync(rule, days, ct).ConfigureAwait(false);
                    return Ok($"Simulation '{sim.RuleName}' ({sim.LookbackDays}d): matches={sim.TotalTriggerMatches}, wouldExecute={sim.WouldExecuteCount}, skippedCond={sim.SkippedByConditionCount}, skippedCooldown={sim.SkippedByCooldownCount}",
                        JsonSerializer.Serialize(sim, JsonOptions));
                }

                case "export-pkg":
                {
                    if (request.Arguments.Count < 2)
                    {
                        return Fail(2, "Usage: export-pkg <ruleId|name> <output.crpkg>");
                    }
                    var rule = await ResolveRuleAsync(request.Arguments[0], ct).ConfigureAwait(false);
                    if (rule is null) return Fail(3, $"Rule not found: {request.Arguments[0]}");
                    var pkg = await _packageService.CreateRulePackageAsync(rule).ConfigureAwait(false);
                    await _packageService.ExportPackageAsync(pkg, request.Arguments[1], ct).ConfigureAwait(false);
                    return Ok($"Exported package to '{request.Arguments[1]}' (SHA256: {pkg.ChecksumSha256})");
                }

                case "import-pkg":
                {
                    if (request.Arguments.Count == 0)
                    {
                        return Fail(2, "Usage: import-pkg <file.crpkg> [--overwrite]");
                    }
                    bool overwrite = request.Arguments.Any(a => string.Equals(a, "--overwrite", StringComparison.OrdinalIgnoreCase));
                    var res = await _packageService.ImportPackageAsync(request.Arguments[0], overwriteExisting: overwrite, allowUnsafeOverride: false, ct: ct).ConfigureAwait(false);
                    if (_automationEngine is not null && res.Imported)
                    {
                        await _automationEngine.ReloadRulesAsync(ct).ConfigureAwait(false);
                    }
                    return res.Imported
                        ? Ok(res.Message)
                        : Fail(5, res.Message);
                }

                case "panic":
                {
                    if (_automationEngine is null) return Fail(4, "ChronoRule GUI engine is not running.");
                    await _automationEngine.TriggerPanicPauseAsync().ConfigureAwait(false);
                    return Ok("Panic pause activated.");
                }

                case "resume-panic":
                {
                    if (_automationEngine is null) return Fail(4, "ChronoRule GUI engine is not running.");
                    await _automationEngine.ResumeFromPanicAsync().ConfigureAwait(false);
                    return Ok("Automation resumed from panic.");
                }

                case "trigger-plugin":
                {
                    if (request.Arguments.Count < 2)
                    {
                        return Fail(2, "Usage: trigger-plugin <pluginId> <componentId>");
                    }
                    if (_automationEngine is null) return Fail(4, "ChronoRule GUI engine is not running.");
                    int n = await _automationEngine.TriggerPluginEventAsync(request.Arguments[0], request.Arguments[1], null, ct).ConfigureAwait(false);
                    return Ok($"Triggered {n} rule(s) for plugin event {request.Arguments[0]}:{request.Arguments[1]}.");
                }

                case "help":
                case "?":
                    return Ok("""
                        ChronoRule CLI v4 commands:
                          status
                          list-rules
                          trigger <ruleId|name>
                          toggle <ruleId|name>
                          activate-profile <profileId|name>
                          simulate <ruleId|name> [days]
                          export-pkg <ruleId|name> <output.crpkg>
                          import-pkg <file.crpkg> [--overwrite]
                          panic | resume-panic
                          trigger-plugin <pluginId> <componentId>
                        """);

                default:
                    return Fail(1, $"Unknown command '{request.Command}'. Run 'help' for usage.");
            }
        }
        catch (Exception ex)
        {
            return Fail(99, ex.Message);
        }
    }

    private async Task<AutomationRule?> ResolveRuleAsync(string idOrName, CancellationToken ct)
    {
        var all = await _ruleRepository.GetAllAsync(ct).ConfigureAwait(false);
        if (Guid.TryParse(idOrName, out var gid))
        {
            return all.FirstOrDefault(r => r.Id == gid);
        }
        return all.FirstOrDefault(r => string.Equals(r.Name.Trim(), idOrName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<CliCommandResponse?> TrySendToRunningInstanceAsync(CliCommandRequest request, int timeoutMs = 1500, CancellationToken ct = default)
    {
        try
        {
            await using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await client.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);

            var jsonReq = JsonSerializer.Serialize(request, CompactJsonOptions);
            using var writer = new StreamWriter(client, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, leaveOpen: true);

            await writer.WriteLineAsync(jsonReq).ConfigureAwait(false);
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(line))
            {
                return null;
            }
            return JsonSerializer.Deserialize<CliCommandResponse>(line, CompactJsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public async Task RunPipeServerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeName,
                    PipeDirection.InOut,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(ct).ConfigureAwait(false);

                using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
                using var writer = new StreamWriter(server, Encoding.UTF8, leaveOpen: true) { AutoFlush = true };

                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(line))
                {
                    var req = JsonSerializer.Deserialize<CliCommandRequest>(line, JsonOptions);
                    var resp = req is null
                        ? Fail(1, "Invalid IPC request.")
                        : await ExecuteAsync(req, ct).ConfigureAwait(false);

                    var respLine = JsonSerializer.Serialize(resp, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
                    await writer.WriteLineAsync(respLine).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                await Task.Delay(250, ct).ConfigureAwait(false);
            }
        }
    }

    public static async Task<CliCommandResponse> RunOfflineCliAsync(string[] args, CancellationToken ct = default)
    {
        var req = ParseArgs(args);
        var baseDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ChronoRule");
        Directory.CreateDirectory(baseDir);

        var logger = new AppLogger(Path.Combine(baseDir, "Logs"));
        var startupService = new RegistryStartupService(logger);
        var settingsService = new SettingsService(startupService, logger, baseDir);
        await settingsService.LoadAsync(ct).ConfigureAwait(false);

        var dbPath = Path.Combine(settingsService.Current.StorageDirectory, "chronorule.db");
        var factory = new SqliteConnectionFactory(dbPath);
        var dbInitializer = new DatabaseInitializer(factory, logger);
        await dbInitializer.InitializeAsync(ct).ConfigureAwait(false);

        var ruleRepo = new RuleRepository(factory);
        var activityRepo = new ActivityRepository(factory);
        var profileRepo = new ContextProfileRepository(factory);
        var varRepo = new VariableRepository(factory);
        var varService = new VariableService(varRepo, logger);
        await varService.InitializeAsync(ct).ConfigureAwait(false);

        var pluginService = new PluginService(factory, settingsService, new SecurityGuard(), logger);
        await pluginService.ReloadPluginsAsync(ct).ConfigureAwait(false);

        var profileService = new ContextProfileService(profileRepo, settingsService, logger);
        await profileService.InitializeAsync(ct).ConfigureAwait(false);

        var evaluator = new ConditionEvaluator(pluginService);
        var simulator = new RuleSimulatorService(activityRepo, evaluator, varService, profileService);
        var pkgService = new RulePackageService(ruleRepo, profileRepo, new SecurityGuard(), settingsService);

        var processor = new CliCommandProcessor(ruleRepo, profileService, simulator, pkgService, null);
        return await processor.ExecuteAsync(req, ct).ConfigureAwait(false);
    }

    private static CliCommandResponse Ok(string output, string? json = null) => new()
    {
        ExitCode = 0,
        Success = true,
        OutputText = output,
        JsonPayload = json
    };

    private static CliCommandResponse Fail(int code, string output) => new()
    {
        ExitCode = code,
        Success = false,
        OutputText = output
    };
}
