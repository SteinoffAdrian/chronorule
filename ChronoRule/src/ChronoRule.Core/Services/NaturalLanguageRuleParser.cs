using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class NaturalLanguageRuleParser : INaturalLanguageRuleParser
{
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(20) };

    public NaturalLanguageRuleParser(ISettingsService settingsService, SecurityGuard securityGuard)
    {
        _settingsService = settingsService;
        _securityGuard = securityGuard;
    }

    public NaturalLanguageParseResult ParseOffline(string prompt, IReadOnlyList<ContextProfile>? profiles = null)
    {
        var raw = (prompt ?? string.Empty).Trim();
        var rule = new AutomationRule
        {
            Name = BuildRuleName(raw),
            Description = raw,
            IsEnabled = false, // Always disabled until user explicitly reviews & activates
            CooldownSeconds = 120
        };

        if (string.IsNullOrWhiteSpace(raw))
        {
            return new NaturalLanguageParseResult
            {
                Success = false,
                ConfidencePercent = 0,
                DraftRule = rule,
                Warnings = { LocalizationManager.Get("Nlp_Warn_Empty") }
            };
        }

        var lower = raw.ToLowerInvariant();
        var notes = new List<string>();
        var warnings = new List<string>();
        int score = 35;

        // 1. Detect Trigger
        if (ParseTrigger(raw, lower, rule.Trigger, out var trigNote))
        {
            notes.Add(trigNote);
            score += 25;
        }
        else
        {
            rule.Trigger.Type = TriggerType.ManualOnly;
            notes.Add(LocalizationManager.Get("Nlp_Note_DefaultManualTrigger"));
        }

        // 2. Detect Conditions (days, time range, battery, idle, profile)
        ParseConditions(raw, lower, rule, profiles, notes, ref score);

        // 3. Detect If/Else or sequential Actions
        ParseActionsOrFlow(raw, lower, rule, profiles, notes, warnings, ref score);

        // 4. Security validation always applies
        var sec = _securityGuard.ValidateRule(rule);
        if (!sec.IsValid && !string.IsNullOrWhiteSpace(sec.ErrorMessage))
        {
            warnings.Add(sec.ErrorMessage);
        }

        rule.IsEnabled = false;
        return new NaturalLanguageParseResult
        {
            Success = rule.Actions.Count > 0 || rule.FlowSteps.Count > 0,
            ConfidencePercent = Math.Clamp(score, 10, 96),
            UsedExternalAi = false,
            DraftRule = rule,
            InterpretationSteps = notes,
            Warnings = warnings
        };
    }

    public async Task<NaturalLanguageParseResult> ParseAsync(
        string prompt,
        IReadOnlyList<ContextProfile>? profiles = null,
        CancellationToken ct = default)
    {
        var settings = _settingsService.Current;
        if (!settings.EnableExternalAiRuleAssistant ||
            string.IsNullOrWhiteSpace(settings.EncryptedAiApiKey))
        {
            return ParseOffline(prompt, profiles);
        }

        var urlCheck = _securityGuard.ValidateExternalAiEndpointUrl(settings.AiEndpointUrl);
        if (!urlCheck.IsValid)
        {
            var fallback = ParseOffline(prompt, profiles);
            fallback.Warnings.Insert(0, urlCheck.ErrorMessage ?? LocalizationManager.Get("Ai_Err_InvalidEndpoint"));
            return fallback;
        }

        var apiKey = DpapiSecretProtector.Unprotect(settings.EncryptedAiApiKey);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            var fallback = ParseOffline(prompt, profiles);
            fallback.Warnings.Insert(0, LocalizationManager.Get("Ai_Err_MissingKey"));
            return fallback;
        }

        try
        {
            var aiDraft = await TryParseWithExternalAiAsync(prompt, settings, apiKey, ct).ConfigureAwait(false);
            if (aiDraft is null)
            {
                var fb = ParseOffline(prompt, profiles);
                fb.Warnings.Add(LocalizationManager.Get("Ai_Warn_FallbackOffline"));
                return fb;
            }

            // Force safety invariants: never auto-enable AI generated rules, pass SecurityGuard
            aiDraft.IsEnabled = false;
            var sec = _securityGuard.ValidateRule(aiDraft);
            var warnings = new List<string>();
            if (!sec.IsValid && !string.IsNullOrWhiteSpace(sec.ErrorMessage))
            {
                warnings.Add(sec.ErrorMessage);
            }

            return new NaturalLanguageParseResult
            {
                Success = aiDraft.Actions.Count > 0 || aiDraft.FlowSteps.Count > 0,
                ConfidencePercent = 88,
                UsedExternalAi = true,
                DraftRule = aiDraft,
                InterpretationSteps =
                {
                    LocalizationManager.Get("Ai_Note_ParsedExternal"),
                    $"Trigger: {aiDraft.Trigger.Summary}"
                },
                Warnings = warnings
            };
        }
        catch (Exception ex)
        {
            var fb = ParseOffline(prompt, profiles);
            fb.Warnings.Add($"{LocalizationManager.Get("Ai_Warn_FallbackOffline")} ({ex.Message})");
            return fb;
        }
    }

    private async Task<AutomationRule?> TryParseWithExternalAiAsync(
        string prompt,
        AppSettings settings,
        string apiKey,
        CancellationToken ct)
    {
        var systemInstruction =
            "You convert natural language automation requests into strict ChronoRule AutomationRule JSON. " +
            "Fields: name, description, cooldownSeconds, trigger { type, targetProcessName, targetWindowTitle, thresholdMinutes, intervalMinutes, scheduleTime }, " +
            "conditions [{ type, startTime, endTime, targetProcessName, targetWindowTitle }], " +
            "actions [{ type, executablePathOrProcess, url, notificationTitle, notificationMessage, volumePercent, brightnessPercent, folderPath }]. " +
            "Always set isEnabled=false. Return ONLY valid JSON object, no markdown.";

        string jsonText;
        if (settings.AiAssistantProvider == AiAssistantProvider.Gemini)
        {
            var model = string.IsNullOrWhiteSpace(settings.AiModelName) ? "gemini-2.5-flash" : settings.AiModelName.Trim();
            var baseUrl = string.IsNullOrWhiteSpace(settings.AiEndpointUrl)
                ? "https://generativelanguage.googleapis.com"
                : settings.AiEndpointUrl.Trim().TrimEnd('/');
            var endpoint = $"{baseUrl}/v1beta/models/{Uri.EscapeDataString(model)}:generateContent";

            var bodyObj = new
            {
                contents = new[]
                {
                    new { role = "user", parts = new[] { new { text = $"{systemInstruction}\n\nUser request:\n{prompt}" } } }
                },
                generationConfig = new { responseMimeType = "application/json", temperature = 0.2 }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(bodyObj), Encoding.UTF8, "application/json")
            };
            req.Headers.Add("x-goog-api-key", apiKey);

            using var resp = await SharedHttpClient.SendAsync(req, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var rawResp = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(rawResp);
            jsonText = doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString() ?? string.Empty;
        }
        else
        {
            var endpoint = settings.AiEndpointUrl.Trim();
            var model = string.IsNullOrWhiteSpace(settings.AiModelName) ? "gpt-4o-mini" : settings.AiModelName.Trim();
            var bodyObj = new
            {
                model,
                temperature = 0.2,
                messages = new object[]
                {
                    new { role = "system", content = systemInstruction },
                    new { role = "user", content = prompt }
                }
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(JsonSerializer.Serialize(bodyObj), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

            using var resp = await SharedHttpClient.SendAsync(req, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var rawResp = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(rawResp);
            jsonText = doc.RootElement
                .GetProperty("choices")[0]
                .GetProperty("message")
                .GetProperty("content")
                .GetString() ?? string.Empty;
        }

        jsonText = StripMarkdownCodeFences(jsonText);
        if (string.IsNullOrWhiteSpace(jsonText)) return null;

        var opts = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };
        opts.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        var parsed = JsonSerializer.Deserialize<AutomationRule>(jsonText, opts);
        if (parsed is null) return null;

        parsed.Id = Guid.NewGuid();
        parsed.IsEnabled = false;
        return parsed;
    }

    private static string StripMarkdownCodeFences(string text)
    {
        var s = text.Trim();
        if (s.StartsWith("```", StringComparison.Ordinal))
        {
            int nl = s.IndexOf('\n');
            if (nl >= 0) s = s[(nl + 1)..];
            int endFence = s.LastIndexOf("```", StringComparison.Ordinal);
            if (endFence >= 0) s = s[..endFence];
        }
        return s.Trim();
    }

    private static string BuildRuleName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return LocalizationManager.Get("Auto_NewRuleDefaultName");
        }
        var clean = Regex.Replace(raw, @"\s+", " ").Trim();
        return clean.Length <= 48 ? clean : clean[..45] + "...";
    }

    private static bool ParseTrigger(string raw, string lower, TriggerConfig trigger, out string note)
    {
        note = string.Empty;

        // Time of day schedule: "a las 22:00", "at 9:30", "às 19:00"
        var scheduleMatch = Regex.Match(raw, @"(?:a las|at|às|cada día a las|todos los días a las)\s*(\d{1,2})[:h](\d{2})?", RegexOptions.IgnoreCase);
        if (scheduleMatch.Success && int.TryParse(scheduleMatch.Groups[1].Value, out int hh) && hh is >= 0 and <= 23)
        {
            int mm = scheduleMatch.Groups[2].Success && int.TryParse(scheduleMatch.Groups[2].Value, out int m) ? Math.Clamp(m, 0, 59) : 0;
            trigger.Type = TriggerType.Schedule;
            trigger.ScheduleTime = new TimeSpan(hh, mm, 0);
            trigger.Recurrence = (lower.Contains("lunes a viernes") || lower.Contains("weekdays") || lower.Contains("días hábiles"))
                ? ScheduleRecurrence.Weekdays
                : ScheduleRecurrence.Daily;
            note = $"Trigger: Schedule {trigger.ScheduleTime:hh\\:mm}";
            return true;
        }

        // Periodic interval: "cada 20 minutos", "every 30 min"
        var everyMatch = Regex.Match(raw, @"(?:cada|every|a cada)\s+(\d{1,3})\s*(?:min|minutos|minutes|m\b|horas?|hours?|h\b)", RegexOptions.IgnoreCase);
        if (everyMatch.Success && int.TryParse(everyMatch.Groups[1].Value, out int iv))
        {
            bool isHours = everyMatch.Value.Contains("hora", StringComparison.OrdinalIgnoreCase) || everyMatch.Value.Contains("hour", StringComparison.OrdinalIgnoreCase);
            int mins = Math.Clamp(isHours ? iv * 60 : iv, 1, 1440);
            if (lower.Contains("continu") || lower.Contains("sin parar") || lower.Contains("uninterrupted"))
            {
                trigger.Type = TriggerType.ContinuousActivityReached;
                trigger.ThresholdMinutes = mins;
                note = $"Trigger: ContinuousActivityReached ({mins}m)";
            }
            else
            {
                trigger.Type = TriggerType.PeriodicInterval;
                trigger.IntervalMinutes = mins;
                note = $"Trigger: PeriodicInterval ({mins}m)";
            }
            return true;
        }

        // Continuous / Daily screen time: "después de 45 min", "al llegar a 2 horas"
        var thresholdMatch = Regex.Match(raw, @"(?:despu[eé]s de|tras|luego de|after|ap[oó]s)\s+(\d{1,3})\s*(?:min|minutos|minutes|horas?|hours?)", RegexOptions.IgnoreCase);
        if (thresholdMatch.Success && int.TryParse(thresholdMatch.Groups[1].Value, out int tm))
        {
            bool isHours = thresholdMatch.Value.Contains("hora", StringComparison.OrdinalIgnoreCase) || thresholdMatch.Value.Contains("hour", StringComparison.OrdinalIgnoreCase);
            int mins = Math.Clamp(isHours ? tm * 60 : tm, 1, 1440);
            if (lower.Contains("inactiv") || lower.Contains("idle") || lower.Contains("ausente"))
            {
                trigger.Type = TriggerType.IdleTimeReached;
                trigger.ThresholdMinutes = mins;
                note = $"Trigger: IdleTimeReached ({mins}m)";
            }
            else if (lower.Contains("día") || lower.Contains("hoy") || lower.Contains("daily") || lower.Contains("diari"))
            {
                trigger.Type = TriggerType.DailyActiveReached;
                trigger.ThresholdMinutes = mins;
                note = $"Trigger: DailyActiveReached ({mins}m)";
            }
            else
            {
                trigger.Type = TriggerType.ContinuousActivityReached;
                trigger.ThresholdMinutes = mins;
                note = $"Trigger: ContinuousActivityReached ({mins}m)";
            }
            return true;
        }

        // Camera / Mic
        if (lower.Contains("cámara") || lower.Contains("camara") || lower.Contains("micrófono") || lower.Contains("microfono") ||
            lower.Contains("camera") || lower.Contains("mic") || lower.Contains("llamada") || lower.Contains("reunión"))
        {
            trigger.Type = TriggerType.CameraOrMicActiveChanged;
            trigger.MediaKind = (lower.Contains("cámara") || lower.Contains("camera")) ? MediaDeviceKind.Camera : MediaDeviceKind.Any;
            trigger.MediaExpectActive = !(lower.Contains("cierre") || lower.Contains("apagu") || lower.Contains("termina") || lower.Contains("off"));
            note = $"Trigger: CameraOrMicActiveChanged ({trigger.MediaExpectActive})";
            return true;
        }

        // Battery
        if (lower.Contains("batería") || lower.Contains("bateria") || lower.Contains("battery") || lower.Contains("cargador") || lower.Contains("enchuf"))
        {
            var pctMatch = Regex.Match(raw, @"(\d{1,2})\s*%");
            trigger.Type = TriggerType.BatteryLowOrPowerChanged;
            trigger.RequirePluggedIn = lower.Contains("enchuf") || lower.Contains("plugged");
            trigger.BatteryPercentThreshold = pctMatch.Success && int.TryParse(pctMatch.Groups[1].Value, out int pct)
                ? Math.Clamp(pct, 5, 95)
                : 25;
            note = $"Trigger: BatteryLowOrPowerChanged ({trigger.BatteryPercentThreshold}%)";
            return true;
        }

        // Wi-Fi
        if (lower.Contains("wifi") || lower.Contains("wi-fi") || lower.Contains("red "))
        {
            trigger.Type = TriggerType.WifiChanged;
            var ssid = ExtractQuotedOrKnownTarget(raw);
            if (!string.IsNullOrWhiteSpace(ssid))
            {
                trigger.WifiMode = WifiTriggerMode.SpecificSsid;
                trigger.TargetWifiSsid = ssid;
            }
            else
            {
                trigger.WifiMode = (lower.Contains("desconect") || lower.Contains("disconnect"))
                    ? WifiTriggerMode.Disconnected
                    : WifiTriggerMode.Connected;
            }
            note = $"Trigger: WifiChanged ({trigger.WifiMode})";
            return true;
        }

        // Tab / Window title focus
        if (lower.Contains("pestaña") || lower.Contains("tab") || lower.Contains("aba") || lower.Contains("título") || lower.Contains("titulo"))
        {
            var target = ExtractQuotedOrKnownTarget(raw);
            if (!string.IsNullOrWhiteSpace(target))
            {
                trigger.Type = TriggerType.TabFocused;
                trigger.TargetWindowTitle = target;
                trigger.TitleMatchMode = TitleMatchMode.Contains;
                note = $"Trigger: TabFocused ('{target}')";
                return true;
            }
        }

        // App Started / Closed / Focused
        var proc = DetectProcessToken(raw, lower);
        if (!string.IsNullOrWhiteSpace(proc))
        {
            if (lower.Contains("cerrar") || lower.Contains("cierra") || lower.Contains("close") || lower.Contains("fechar"))
            {
                trigger.Type = TriggerType.ApplicationClosed;
            }
            else if (lower.Contains("enfoc") || lower.Contains("focus") || lower.Contains("entro a") || lower.Contains("paso a"))
            {
                trigger.Type = TriggerType.ApplicationFocused;
            }
            else
            {
                trigger.Type = TriggerType.ApplicationStarted;
            }
            trigger.TargetProcessName = proc;
            note = $"Trigger: {trigger.Type} ({proc})";
            return true;
        }

        // Watched folder
        if (lower.Contains("descargas") || lower.Contains("downloads") || lower.Contains("archivo nuevo") || lower.Contains("new file"))
        {
            trigger.Type = TriggerType.WatchedFolderFileCreated;
            trigger.WatchedFolderPath = @"%USERPROFILE%\Downloads";
            trigger.WatchedFileExtension = "*";
            note = "Trigger: WatchedFolderFileCreated";
            return true;
        }

        // Return from idle
        if (lower.Contains("vuelvo") || lower.Contains("regreso") || lower.Contains("retomo") || lower.Contains("resume") || lower.Contains("voltar"))
        {
            trigger.Type = TriggerType.ActivityResumed;
            trigger.MinimumIdleMinutesForResume = 10;
            note = "Trigger: ActivityResumed";
            return true;
        }

        return false;
    }

    private static void ParseConditions(
        string raw,
        string lower,
        AutomationRule rule,
        IReadOnlyList<ContextProfile>? profiles,
        List<string> notes,
        ref int score)
    {
        // Time range "entre 09:00 y 18:00" or "from 9 to 18"
        var rangeMatch = Regex.Match(raw, @"(?:entre|between)\s+(?:las\s+)?(\d{1,2})(?::(\d{2}))?\s*(?:y|and|e)\s*(?:las\s+)?(\d{1,2})(?::(\d{2}))?", RegexOptions.IgnoreCase);
        if (rangeMatch.Success &&
            int.TryParse(rangeMatch.Groups[1].Value, out int h1) &&
            int.TryParse(rangeMatch.Groups[3].Value, out int h2))
        {
            int m1 = rangeMatch.Groups[2].Success && int.TryParse(rangeMatch.Groups[2].Value, out int pm1) ? pm1 : 0;
            int m2 = rangeMatch.Groups[4].Success && int.TryParse(rangeMatch.Groups[4].Value, out int pm2) ? pm2 : 0;
            rule.Conditions.Add(new ConditionConfig
            {
                Type = ConditionType.TimeRange,
                StartTime = new TimeSpan(Math.Clamp(h1, 0, 23), Math.Clamp(m1, 0, 59), 0),
                EndTime = new TimeSpan(Math.Clamp(h2, 0, 23), Math.Clamp(m2, 0, 59), 0)
            });
            notes.Add($"Condition: TimeRange {h1:D2}:{m1:D2}-{h2:D2}:{m2:D2}");
            score += 10;
        }

        // Days of week
        if (lower.Contains("lunes a viernes") || lower.Contains("días hábiles") || lower.Contains("weekdays") || lower.Contains("segunda a sexta"))
        {
            rule.Conditions.Add(new ConditionConfig
            {
                Type = ConditionType.DaysOfWeek,
                DaysOfWeek = { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday }
            });
            notes.Add("Condition: Weekdays");
            score += 10;
        }
        else if (lower.Contains("fin de semana") || lower.Contains("fines de semana") || lower.Contains("weekend") || lower.Contains("fim de semana"))
        {
            rule.Conditions.Add(new ConditionConfig
            {
                Type = ConditionType.DaysOfWeek,
                DaysOfWeek = { DayOfWeek.Saturday, DayOfWeek.Sunday }
            });
            notes.Add("Condition: Weekends");
            score += 10;
        }

        // Context profile condition if mentioned alongside "en modo" / "con perfil"
        if (profiles is not null)
        {
            foreach (var p in profiles)
            {
                if ((lower.Contains($"perfil {p.Name.ToLowerInvariant()}") || lower.Contains($"modo {p.Name.ToLowerInvariant()}")) &&
                    !lower.Contains("activar") && !lower.Contains("cambiar a") && !lower.Contains("switch to"))
                {
                    rule.Conditions.Add(new ConditionConfig
                    {
                        Type = ConditionType.ContextProfileActive,
                        TargetContextProfileId = p.Id,
                        TargetContextProfileName = p.Name
                    });
                    notes.Add($"Condition: Profile '{p.Name}'");
                    score += 8;
                    break;
                }
            }
        }
    }

    private static void ParseActionsOrFlow(
        string raw,
        string lower,
        AutomationRule rule,
        IReadOnlyList<ContextProfile>? profiles,
        List<string> notes,
        List<string> warnings,
        ref int score)
    {
        var actions = new List<ActionConfig>();
        int order = 0;

        // Open URL
        var urlMatch = Regex.Match(raw, @"https?://[^\s""']+", RegexOptions.IgnoreCase);
        if (urlMatch.Success)
        {
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.OpenUrl,
                Url = urlMatch.Value.TrimEnd('.', ',', ';')
            });
            notes.Add($"Action: OpenUrl ({urlMatch.Value})");
            score += 12;
        }

        // Volume
        var volMatch = Regex.Match(raw, @"(?:volumen|volume)\s*(?:a|al|en|to|=)?\s*(\d{1,3})\s*%?", RegexOptions.IgnoreCase);
        if (volMatch.Success && int.TryParse(volMatch.Groups[1].Value, out int vol))
        {
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.SetSystemVolume,
                VolumePercent = Math.Clamp(vol, 0, 100)
            });
            notes.Add($"Action: Volume {Math.Clamp(vol, 0, 100)}%");
            score += 12;
        }
        else if (lower.Contains("silenciar") || lower.Contains("mute"))
        {
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.SetSystemVolume,
                VolumePercent = 0
            });
            notes.Add("Action: Mute Volume (0%)");
            score += 10;
        }

        // Brightness
        var brightMatch = Regex.Match(raw, @"(?:brillo|brightness|brilho)\s*(?:a|al|en|to|=)?\s*(\d{1,3})\s*%?", RegexOptions.IgnoreCase);
        if (brightMatch.Success && int.TryParse(brightMatch.Groups[1].Value, out int br))
        {
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.SetScreenBrightness,
                BrightnessPercent = Math.Clamp(br, 10, 100)
            });
            notes.Add($"Action: Brightness {Math.Clamp(br, 10, 100)}%");
            score += 12;
        }

        // Focus Assist
        if (lower.Contains("no molestar") || lower.Contains("focus assist") || lower.Contains("não perturbe") || lower.Contains("silenciar alertas"))
        {
            bool enable = !(lower.Contains("desactivar") || lower.Contains("disable") || lower.Contains("quitar"));
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.SetFocusAssistMode,
                FocusAssistEnable = enable
            });
            notes.Add($"Action: FocusAssist ({enable})");
            score += 10;
        }

        // Power plan
        if (lower.Contains("ahorro de energía") || lower.Contains("ahorro de bateria") || lower.Contains("power saver"))
        {
            actions.Add(new ActionConfig { Order = order++, Type = ActionType.SetPowerPlan, PowerPlan = PowerPlanMode.PowerSaver });
            notes.Add("Action: PowerPlan=PowerSaver");
            score += 10;
        }
        else if (lower.Contains("alto rendimiento") || lower.Contains("high performance"))
        {
            actions.Add(new ActionConfig { Order = order++, Type = ActionType.SetPowerPlan, PowerPlan = PowerPlanMode.HighPerformance });
            notes.Add("Action: PowerPlan=HighPerformance");
            score += 10;
        }

        // Context Profile switch
        if (profiles is not null && (lower.Contains("perfil") || lower.Contains("modo") || lower.Contains("profile")))
        {
            foreach (var p in profiles)
            {
                if (lower.Contains(p.Name.ToLowerInvariant()) ||
                    (lower.Contains("estudio") && p.Name.Contains("Estudio", StringComparison.OrdinalIgnoreCase)) ||
                    (lower.Contains("trabajo") && p.Name.Contains("Trabajo", StringComparison.OrdinalIgnoreCase)) ||
                    (lower.Contains("reunión") && p.Name.Contains("Reunión", StringComparison.OrdinalIgnoreCase)))
                {
                    actions.Add(new ActionConfig
                    {
                        Order = order++,
                        Type = ActionType.SwitchContextProfile,
                        TargetContextProfileId = p.Id,
                        TargetContextProfileName = p.Name
                    });
                    notes.Add($"Action: SwitchProfile '{p.Name}'");
                    score += 10;
                    break;
                }
            }
        }

        // Organize folder
        if (lower.Contains("ordenar") || lower.Contains("organizar") || lower.Contains("organize"))
        {
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.OrganizeFolderByRules,
                FolderPath = @"%USERPROFILE%\Downloads"
            });
            notes.Add("Action: Organize Downloads");
            score += 12;
        }

        // Close / Minimize window/app
        if (lower.Contains("minimizar") || lower.Contains("minimize"))
        {
            var target = ExtractQuotedOrKnownTarget(raw);
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.MinimizeWindow,
                TargetWindowTitle = target ?? string.Empty,
                ExecutablePathOrProcess = target is null ? (DetectProcessToken(raw, lower) ?? string.Empty) : string.Empty
            });
            notes.Add("Action: MinimizeWindow");
            score += 10;
        }

        if (lower.Contains("bloquear pantalla") || lower.Contains("bloquear pc") || lower.Contains("lock screen") || lower.Contains("lock workstation"))
        {
            actions.Add(new ActionConfig { Order = order++, Type = ActionType.LockWorkstation });
            notes.Add("Action: LockWorkstation");
            score += 12;
        }

        if (lower.Contains("suspender") || lower.Contains("sleep pc") || lower.Contains("suspend"))
        {
            actions.Add(new ActionConfig { Order = order++, Type = ActionType.SuspendSystem, RequireConfirmation = true });
            notes.Add("Action: SuspendSystem");
            warnings.Add(LocalizationManager.Get("Nlp_Warn_DestructiveAction"));
            score += 10;
        }

        // Clipboard / Note / Sound / Notification
        if (lower.Contains("sonido") || lower.Contains("alerta sonora") || lower.Contains("beep") || lower.Contains("som"))
        {
            actions.Add(new ActionConfig { Order = order++, Type = ActionType.PlaySystemSound });
            notes.Add("Action: PlaySystemSound");
            score += 8;
        }

        if (lower.Contains("nota") || lower.Contains("bitácora") || lower.Contains("journal") || lower.Contains("log "))
        {
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.WriteNoteToFile,
                NoteFileName = "notas-rapidas.txt",
                NoteContent = "{date} {time} · {rule} · {app} ({tab})"
            });
            notes.Add("Action: WriteNoteToFile");
            score += 10;
        }

        if (lower.Contains("avis") || lower.Contains("notifi") || lower.Contains("recorda") || lower.Contains("alert") ||
            lower.Contains("descans") || lower.Contains("break") || actions.Count == 0)
        {
            actions.Add(new ActionConfig
            {
                Order = order++,
                Type = ActionType.ShowNotification,
                NotificationTitle = BuildRuleName(raw),
                NotificationMessage = raw
            });
            notes.Add("Action: ShowNotification");
            score += 10;
        }

        // Support "si ... sino ..." -> generate FlowSteps IfElse branch!
        if ((lower.Contains("si está enchuf") || lower.Contains("if plugged")) &&
            (lower.Contains("sino") || lower.Contains("si no") || lower.Contains("else")))
        {
            rule.FlowSteps.Add(new FlowStep
            {
                Id = "if_nlp_power",
                StepType = FlowStepType.IfElse,
                Label = "If PluggedIn",
                Conditions = { new ConditionConfig { Type = ConditionType.BatteryOrPowerState, ExpectPluggedIn = true } },
                ThenSteps = actions.Take(1).Select(a => new FlowStep { StepType = FlowStepType.Action, Action = a }).ToList(),
                ElseSteps = actions.Skip(1).Select(a => new FlowStep { StepType = FlowStepType.Action, Action = a }).ToList()
            });
            notes.Add("Flow: IfElse branch generated");
            score += 8;
        }
        else
        {
            rule.Actions.AddRange(actions);
        }
    }

    private static string? ExtractQuotedOrKnownTarget(string raw)
    {
        var q = Regex.Match(raw, @"[""'«»]([^""'«»]{2,60})[""'«»]");
        if (q.Success) return q.Groups[1].Value.Trim();

        string[] knownSites = { "YouTube", "Netflix", "Twitch", "Discord", "Notion", "GitHub", "Campus", "Slack", "Spotify", "Steam" };
        foreach (var site in knownSites)
        {
            if (raw.Contains(site, StringComparison.OrdinalIgnoreCase))
            {
                return site;
            }
        }
        return null;
    }

    private static string? DetectProcessToken(string raw, string lower)
    {
        var knownApps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["vs code"] = "code",
            ["vscode"] = "code",
            ["visual studio code"] = "code",
            ["visual studio"] = "devenv",
            ["chrome"] = "chrome",
            ["edge"] = "msedge",
            ["firefox"] = "firefox",
            ["obsidian"] = "obsidian",
            ["discord"] = "discord",
            ["spotify"] = "spotify",
            ["steam"] = "steam",
            ["word"] = "winword",
            ["excel"] = "excel",
            ["notion"] = "notion",
            ["zoom"] = "zoom",
            ["teams"] = "ms-teams"
        };

        foreach (var kv in knownApps)
        {
            if (lower.Contains(kv.Key))
            {
                return kv.Value;
            }
        }

        var exeMatch = Regex.Match(raw, @"\b([a-zA-Z0-9_-]{2,32}\.exe)\b", RegexOptions.IgnoreCase);
        return exeMatch.Success ? SecurityGuard.NormalizeProcessName(exeMatch.Groups[1].Value) : null;
    }
}
