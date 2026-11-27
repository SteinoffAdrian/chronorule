using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class LocalApiServerService : ILocalApiServerService
{
    private const int MaxBodyBytes = 64 * 1024;

    private readonly IRuleRepository _ruleRepository;
    private readonly IAutomationEngine _automationEngine;
    private readonly IRuleSimulatorService _simulatorService;
    private readonly IContextProfileService _profileService;
    private readonly IActivityMonitorService _monitorService;
    private readonly IAppLogger _logger;

    private readonly SemaphoreSlim _sync = new(1, 1);
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private string _bearerToken = string.Empty;
    private bool _disposed;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public bool IsListening { get; private set; }
    public int ActivePort { get; private set; }

    public LocalApiServerService(
        IRuleRepository ruleRepository,
        IAutomationEngine automationEngine,
        IRuleSimulatorService simulatorService,
        IContextProfileService profileService,
        IActivityMonitorService monitorService,
        IAppLogger logger)
    {
        _ruleRepository = ruleRepository;
        _automationEngine = automationEngine;
        _simulatorService = simulatorService;
        _profileService = profileService;
        _monitorService = monitorService;
        _logger = logger;
    }

    public async Task ApplySettingsAsync(AppSettings settings)
    {
        await _sync.WaitAsync().ConfigureAwait(false);
        try
        {
            _bearerToken = settings.LocalApiToken?.Trim() ?? string.Empty;
            int targetPort = Math.Clamp(settings.LocalApiPort, 1024, 65535);

            if (!settings.LocalApiEnabled || string.IsNullOrWhiteSpace(_bearerToken))
            {
                await StopCoreAsync().ConfigureAwait(false);
                return;
            }

            if (IsListening && ActivePort == targetPort)
            {
                return;
            }

            await StopCoreAsync().ConfigureAwait(false);

            var listener = new HttpListener();
            // Strictly bind to loopback only (127.0.0.1) — never accept remote connections
            listener.Prefixes.Add($"http://127.0.0.1:{targetPort}/");
            listener.Start();

            _listener = listener;
            _cts = new CancellationTokenSource();
            ActivePort = targetPort;
            IsListening = true;
            _acceptTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
            _logger.Info(nameof(LocalApiServerService), $"API local escuchando en http://127.0.0.1:{targetPort}/");
        }
        catch (Exception ex)
        {
            IsListening = false;
            ActivePort = 0;
            _logger.Error(nameof(LocalApiServerService), "No se pudo iniciar el servidor API local.", ex);
        }
        finally
        {
            _sync.Release();
        }
    }

    public async Task StopAsync()
    {
        await _sync.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _sync.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        IsListening = false;
        ActivePort = 0;

        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        try { _listener?.Close(); } catch { }

        if (_acceptTask is not null)
        {
            try { await _acceptTask.ConfigureAwait(false); } catch { }
        }

        _cts?.Dispose();
        _cts = null;
        _listener = null;
        _acceptTask = null;
    }

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext? context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch
            {
                break;
            }

            _ = Task.Run(() => HandleRequestSafeAsync(context, ct), ct);
        }
    }

    private async Task HandleRequestSafeAsync(HttpListenerContext ctx, CancellationToken ct)
    {
        try
        {
            if (!IsAuthorized(ctx.Request))
            {
                await WriteJsonAsync(ctx.Response, HttpStatusCode.Unauthorized, new { error = "Unauthorized" }).ConfigureAwait(false);
                return;
            }

            if (ctx.Request.ContentLength64 > MaxBodyBytes)
            {
                await WriteJsonAsync(ctx.Response, HttpStatusCode.RequestEntityTooLarge, new { error = "Payload too large" }).ConfigureAwait(false);
                return;
            }

            var path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
            if (string.IsNullOrEmpty(path)) path = "/";
            var method = ctx.Request.HttpMethod.ToUpperInvariant();

            if (method == "GET" && path == "/api/status")
            {
                await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new
                {
                    monitoring = _monitorService.IsRunning,
                    engineRunning = _automationEngine.IsRunning,
                    panicPaused = _automationEngine.IsPanicPaused,
                    guestMode = _monitorService.IsGuestMode,
                    activeProfile = _profileService.ActiveProfile?.Name ?? string.Empty,
                    currentApp = _monitorService.CurrentForegroundWindow?.ProcessName ?? string.Empty
                }).ConfigureAwait(false);
                return;
            }

            if (method == "GET" && path == "/api/rules")
            {
                var rules = await _ruleRepository.GetAllAsync(ct).ConfigureAwait(false);
                await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, rules.Select(r => new
                {
                    id = r.Id,
                    name = r.Name,
                    isEnabled = r.IsEnabled,
                    priority = r.Priority,
                    trigger = r.Trigger.Type.ToString(),
                    lastExecutedUtc = r.LastExecutedUtc
                })).ConfigureAwait(false);
                return;
            }

            if (method == "GET" && path == "/api/profiles")
            {
                var profiles = await _profileService.GetAllAsync(ct).ConfigureAwait(false);
                var activeId = _profileService.ActiveProfile?.Id;
                await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, profiles.Select(p => new
                {
                    id = p.Id,
                    name = p.Name,
                    isActive = p.Id == activeId,
                    isEnabled = p.IsEnabled
                })).ConfigureAwait(false);
                return;
            }

            if (method == "POST" && path == "/api/panic")
            {
                await _automationEngine.TriggerPanicPauseAsync().ConfigureAwait(false);
                await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new { panicPaused = true }).ConfigureAwait(false);
                return;
            }

            if (method == "POST" && path == "/api/panic/resume")
            {
                await _automationEngine.ResumeFromPanicAsync().ConfigureAwait(false);
                await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new { panicPaused = false }).ConfigureAwait(false);
                return;
            }

            if (method == "POST" && path.StartsWith("/api/rules/", StringComparison.Ordinal))
            {
                var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 4 && Guid.TryParse(parts[2], out var ruleId))
                {
                    if (parts[3] == "trigger")
                    {
                        var log = await _automationEngine.ExecuteRuleManuallyAsync(ruleId, ct).ConfigureAwait(false);
                        await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new
                        {
                            ruleId = log.RuleId,
                            ruleName = log.RuleName,
                            status = log.Status.ToString(),
                            message = log.ResultMessage
                        }).ConfigureAwait(false);
                        return;
                    }

                    if (parts[3] == "toggle")
                    {
                        var rule = await _ruleRepository.GetByIdAsync(ruleId, ct).ConfigureAwait(false);
                        if (rule is null)
                        {
                            await WriteJsonAsync(ctx.Response, HttpStatusCode.NotFound, new { error = "Rule not found" }).ConfigureAwait(false);
                            return;
                        }
                        rule.IsEnabled = !rule.IsEnabled;
                        await _ruleRepository.SaveAsync(rule, ct).ConfigureAwait(false);
                        await _automationEngine.ReloadRulesAsync(ct).ConfigureAwait(false);
                        await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new { id = rule.Id, isEnabled = rule.IsEnabled }).ConfigureAwait(false);
                        return;
                    }

                    if (parts[3] == "simulate")
                    {
                        var rule = await _ruleRepository.GetByIdAsync(ruleId, ct).ConfigureAwait(false);
                        if (rule is null)
                        {
                            await WriteJsonAsync(ctx.Response, HttpStatusCode.NotFound, new { error = "Rule not found" }).ConfigureAwait(false);
                            return;
                        }
                        var sim = await _simulatorService.SimulateRuleAsync(rule, 14, ct).ConfigureAwait(false);
                        await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new
                        {
                            ruleId = sim.RuleId,
                            lookbackDays = sim.LookbackDays,
                            totalTriggerMatches = sim.TotalTriggerMatches,
                            wouldExecuteCount = sim.WouldExecuteCount,
                            skippedByConditionCount = sim.SkippedByConditionCount
                        }).ConfigureAwait(false);
                        return;
                    }
                }
            }

            if (method == "POST" && path.StartsWith("/api/profiles/", StringComparison.Ordinal))
            {
                var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 4 && parts[3] == "activate" && Guid.TryParse(parts[2], out var profileId))
                {
                    var activated = await _profileService.SetActiveProfileAsync(profileId, isAutomatic: false, reason: "Local API", ct: ct).ConfigureAwait(false);
                    if (activated is null)
                    {
                        await WriteJsonAsync(ctx.Response, HttpStatusCode.NotFound, new { error = "Profile not found" }).ConfigureAwait(false);
                        return;
                    }
                    await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new { id = activated.Id, name = activated.Name }).ConfigureAwait(false);
                    return;
                }
            }

            if (method == "POST" && path == "/api/plugins/trigger")
            {
                var body = await ReadBodyStringAsync(ctx.Request, ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
                var pluginId = doc.RootElement.TryGetProperty("pluginId", out var pid) ? pid.GetString() ?? string.Empty : string.Empty;
                var compId = doc.RootElement.TryGetProperty("componentId", out var cid) ? cid.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrWhiteSpace(pluginId) || string.IsNullOrWhiteSpace(compId))
                {
                    await WriteJsonAsync(ctx.Response, HttpStatusCode.BadRequest, new { error = "pluginId and componentId required" }).ConfigureAwait(false);
                    return;
                }
                int count = await _automationEngine.TriggerPluginEventAsync(pluginId, compId, null, ct).ConfigureAwait(false);
                await WriteJsonAsync(ctx.Response, HttpStatusCode.OK, new { triggeredRules = count }).ConfigureAwait(false);
                return;
            }

            await WriteJsonAsync(ctx.Response, HttpStatusCode.NotFound, new { error = "Endpoint not found" }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            try
            {
                await WriteJsonAsync(ctx.Response, HttpStatusCode.InternalServerError, new { error = ex.Message }).ConfigureAwait(false);
            }
            catch
            {
            }
        }
    }

    private bool IsAuthorized(HttpListenerRequest request)
    {
        if (string.IsNullOrWhiteSpace(_bearerToken))
        {
            return false;
        }

        var auth = request.Headers["Authorization"];
        if (string.IsNullOrWhiteSpace(auth) || !auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidate = auth["Bearer ".Length..].Trim();
        var expectedBytes = Encoding.UTF8.GetBytes(_bearerToken);
        var actualBytes = Encoding.UTF8.GetBytes(candidate);
        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static async Task<string> ReadBodyStringAsync(HttpListenerRequest req, CancellationToken ct)
    {
        if (!req.HasEntityBody) return string.Empty;
        using var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8);
        char[] buf = new char[MaxBodyBytes];
        int read = await reader.ReadBlockAsync(buf, 0, buf.Length).ConfigureAwait(false);
        return new string(buf, 0, read);
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, HttpStatusCode status, object payload)
    {
        var json = JsonSerializer.Serialize(payload, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        response.StatusCode = (int)status;
        response.ContentType = "application/json; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        response.Close();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Close(); } catch { }
        _cts?.Dispose();
        _sync.Dispose();
    }
}
