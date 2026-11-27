using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using ChronoRule.Core.Interfaces;
using ChronoRule.Core.Localization;
using ChronoRule.Core.Models;

namespace ChronoRule.Core.Services;

public sealed class UsageReportService : IUsageReportService
{
    private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    private readonly IActivityRepository _activityRepository;
    private readonly IFocusAnalyticsService _focusAnalytics;
    private readonly ISettingsService _settingsService;
    private readonly SecurityGuard _securityGuard;
    private readonly INotificationService _notificationService;
    private readonly IAppLogger _logger;

    public UsageReportService(
        IActivityRepository activityRepository,
        IFocusAnalyticsService focusAnalytics,
        ISettingsService settingsService,
        SecurityGuard securityGuard,
        INotificationService notificationService,
        IAppLogger logger)
    {
        _activityRepository = activityRepository;
        _focusAnalytics = focusAnalytics;
        _settingsService = settingsService;
        _securityGuard = securityGuard;
        _notificationService = notificationService;
        _logger = logger;
    }

    public async Task<UsageReportDocument> BuildReportAsync(
        DateTime startLocal,
        DateTime endLocal,
        string reportKind = "Custom",
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default)
    {
        var startDay = startLocal.Date;
        var endDay = endLocal.Date < startDay ? startDay : endLocal.Date;
        bool excludeIdle = _settingsService.Current.ExcludeIdleFromStatistics;

        var focus = await _focusAnalytics.AnalyzeFocusQualityAsync(startDay, endDay, categoryId, processFilter, ct).ConfigureAwait(false);
        var insights = await _focusAnalytics.GenerateInsightsAsync(endDay, lookbackDays: 21, ct).ConfigureAwait(false);

        var appTotals = new Dictionary<long, AppUsageStat>();
        var catTotals = new Dictionary<long, CategoryUsageStat>();
        long totalIdle = 0;

        for (var d = startDay; d <= endDay; d = d.AddDays(1))
        {
            var daily = await _activityRepository.GetDailyStatsAsync(d, categoryId, processFilter, excludeIdle, ct).ConfigureAwait(false);
            totalIdle += daily.TotalIdleSeconds;

            foreach (var app in daily.TopApplications)
            {
                if (!appTotals.TryGetValue(app.ApplicationId, out var acc))
                {
                    acc = new AppUsageStat
                    {
                        ApplicationId = app.ApplicationId,
                        ProcessName = app.ProcessName,
                        ApplicationName = app.ApplicationName,
                        CategoryId = app.CategoryId,
                        CategoryName = app.CategoryName,
                        CategoryColorHex = app.CategoryColorHex
                    };
                    appTotals[app.ApplicationId] = acc;
                }
                acc.TotalSeconds += app.TotalSeconds;
                acc.SessionCount += app.SessionCount;
            }

            foreach (var cat in daily.CategoryDistribution)
            {
                if (!catTotals.TryGetValue(cat.CategoryId, out var acc))
                {
                    acc = new CategoryUsageStat
                    {
                        CategoryId = cat.CategoryId,
                        CategoryName = cat.CategoryName,
                        ColorHex = cat.ColorHex
                    };
                    catTotals[cat.CategoryId] = acc;
                }
                acc.TotalSeconds += cat.TotalSeconds;
                acc.SessionCount += cat.SessionCount;
            }
        }

        long denom = Math.Max(1, appTotals.Values.Sum(x => x.TotalSeconds));
        var topApps = appTotals.Values.OrderByDescending(x => x.TotalSeconds).Take(10).ToList();
        foreach (var a in topApps) a.Percentage = Math.Round(a.TotalSeconds * 100.0 / denom, 1);

        var topCats = catTotals.Values.OrderByDescending(x => x.TotalSeconds).ToList();
        foreach (var c in topCats) c.Percentage = Math.Round(c.TotalSeconds * 100.0 / denom, 1);

        string title = startDay == endDay
            ? LocalizationManager.Format("Rep_TitleSingleDayFormat", reportKind, startDay)
            : LocalizationManager.Format("Rep_TitleRangeFormat", reportKind, startDay, endDay);

        var plain = new StringBuilder();
        plain.AppendLine($"ChronoRule v4 — {title}");
        plain.AppendLine($"{LocalizationManager.Get("Stat_FocusScoreLabel")}: {focus.FocusScore}/100");
        plain.AppendLine($"{LocalizationManager.Get("Stat_KpiTotalActive")}: {FormatDuration(focus.TotalActiveSeconds)}");
        plain.AppendLine($"{LocalizationManager.Get("Stat_KpiTotalIdle")}: {FormatDuration(totalIdle)}");
        plain.AppendLine($"{LocalizationManager.Get("Stat_DeepBlocksLabel")}: {focus.DeepBlocksCount} ({focus.DeepFocusMinutes} min)");
        plain.AppendLine($"{LocalizationManager.Get("Stat_InterruptionsLabel")}: {focus.InterruptionsCount} · {LocalizationManager.Get("Stat_ContextSwitchesLabel")}: {focus.ContextSwitchesCount}");
        plain.AppendLine($"{LocalizationManager.Get("Stat_RecoveryTimeLabel")}: {focus.AverageRecoverySeconds:F0}s avg / {focus.MedianRecoverySeconds:F0}s med");
        plain.AppendLine($"{LocalizationManager.Get("Stat_GoalStreakLabel")}: {focus.CurrentGoalStreakDays} ({LocalizationManager.Get("Stat_BestStreakLabel")}: {focus.BestGoalStreakDays})");

        if (topApps.Count > 0)
        {
            plain.AppendLine();
            plain.AppendLine(LocalizationManager.Get("Stat_TimePerAppTitle") + ":");
            foreach (var a in topApps.Take(5))
            {
                plain.AppendLine($"- {a.ApplicationName}: {FormatDuration(a.TotalSeconds)} ({a.Percentage:F1}%)");
            }
        }

        var md = new StringBuilder();
        md.AppendLine($"# ChronoRule — {title}");
        md.AppendLine();
        md.AppendLine($"_{LocalizationManager.Get("Rep_GeneratedAt")}: {DateTime.Now:yyyy-MM-dd HH:mm}_");
        md.AppendLine();
        md.AppendLine($"## {LocalizationManager.Get("Rep_SectionFocus")}");
        md.AppendLine($"- **{LocalizationManager.Get("Stat_FocusScoreLabel")}**: {focus.FocusScore}/100");
        md.AppendLine($"- **{LocalizationManager.Get("Stat_KpiTotalActive")}**: {FormatDuration(focus.TotalActiveSeconds)}");
        md.AppendLine($"- **{LocalizationManager.Get("Stat_KpiTotalIdle")}**: {FormatDuration(totalIdle)}");
        md.AppendLine($"- **{LocalizationManager.Get("Stat_DeepBlocksLabel")}**: {focus.DeepBlocksCount} ({focus.DeepFocusMinutes} min)");
        md.AppendLine($"- **{LocalizationManager.Get("Stat_InterruptionsLabel")}**: {focus.InterruptionsCount} ({LocalizationManager.Get("Stat_ContextSwitchesLabel")}: {focus.ContextSwitchesCount})");
        md.AppendLine($"- **{LocalizationManager.Get("Stat_RecoveryTimeLabel")}**: {focus.AverageRecoverySeconds:F0}s avg / {focus.MedianRecoverySeconds:F0}s med");
        md.AppendLine($"- **{LocalizationManager.Get("Stat_GoalStreakLabel")}**: {focus.CurrentGoalStreakDays} ({LocalizationManager.Get("Stat_BestStreakLabel")}: {focus.BestGoalStreakDays})");
        md.AppendLine();

        if (topCats.Count > 0)
        {
            md.AppendLine($"## {LocalizationManager.Get("Stat_CategoryDistTitle")}");
            foreach (var c in topCats)
            {
                md.AppendLine($"- **{c.CategoryName}**: {FormatDuration(c.TotalSeconds)} ({c.Percentage:F1}%)");
            }
            md.AppendLine();
        }

        if (topApps.Count > 0)
        {
            md.AppendLine($"## {LocalizationManager.Get("Stat_TimePerAppTitle")}");
            foreach (var a in topApps)
            {
                md.AppendLine($"- **{a.ApplicationName}** ({a.CategoryName}): {FormatDuration(a.TotalSeconds)} ({a.Percentage:F1}%)");
            }
            md.AppendLine();
        }

        if (focus.DeepBlocks.Count > 0)
        {
            md.AppendLine($"## {LocalizationManager.Get("Stat_DeepBlocksListTitle")}");
            foreach (var b in focus.DeepBlocks.Take(12))
            {
                md.AppendLine($"- `{b.TimeRangeText}` — **{b.PrimaryApplicationName}** ({b.DurationMinutes} min · {b.CategoryName})");
            }
            md.AppendLine();
        }

        if (insights.Count > 0)
        {
            md.AppendLine($"## {LocalizationManager.Get("Stat_InsightsTitle")}");
            foreach (var ins in insights)
            {
                md.AppendLine($"- **{ins.Title}**: {ins.Description}");
            }
        }

        var html = BuildHtmlDocument(title, focus, totalIdle, topCats, topApps, insights);

        return new UsageReportDocument
        {
            Kind = reportKind,
            Title = title,
            GeneratedAtLocal = DateTime.Now,
            PlainTextSummary = plain.ToString().TrimEnd(),
            MarkdownContent = md.ToString().TrimEnd(),
            HtmlContent = html
        };
    }

    public async Task ExportReadableReportAsync(
        string filePath,
        DateTime startLocal,
        DateTime endLocal,
        string reportKind = "Custom",
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default)
    {
        var doc = await BuildReportAsync(startLocal, endLocal, reportKind, categoryId, processFilter, ct).ConfigureAwait(false);
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        string content = ext is ".html" or ".htm"
            ? doc.HtmlContent
            : ext == ".md"
                ? doc.MarkdownContent
                : doc.PlainTextSummary;

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(filePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct).ConfigureAwait(false);
    }

    public async Task ExportEnhancedCsvAsync(
        string filePath,
        DateTime startLocal,
        DateTime endLocal,
        long? categoryId = null,
        string? processFilter = null,
        CancellationToken ct = default)
    {
        var startDay = startLocal.Date;
        var endDay = endLocal.Date < startDay ? startDay : endLocal.Date;
        var settings = _settingsService.Current;
        var weights = settings.CategoryFocusWeights ?? AppSettings.CreateDefaultCategoryFocusWeights();

        var sessions = await _activityRepository.QuerySessionsAsync(
            startDay,
            endDay,
            categoryId,
            string.IsNullOrWhiteSpace(processFilter) ? null : processFilter.Trim(),
            includeIdle: true,
            limit: 100000,
            ct).ConfigureAwait(false);

        var focus = await _focusAnalytics.AnalyzeFocusQualityAsync(startDay, endDay, categoryId, processFilter, ct).ConfigureAwait(false);

        var sb = new StringBuilder();
        sb.AppendLine("Section,DateLocal,MetricOrProcess,ApplicationOrDetail,Category,StartLocal,EndLocal,DurationSeconds,FocusWeight,FocusScore,DeepMinutes,DeepBlocks,Interruptions,ContextSwitches,AvgRecoverySeconds,GoalMet,TabIdentifier,WindowTitle");

        foreach (var day in focus.DailyTrend)
        {
            sb.Append("DailyFocus").Append(',')
              .Append(day.DateLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append("Summary").Append(',')
              .Append(EscapeCsv(day.DayLabel)).Append(',')
              .Append("All").Append(',')
              .Append(day.DateLocal.ToString("yyyy-MM-dd 00:00:00", CultureInfo.InvariantCulture)).Append(',')
              .Append(day.DateLocal.ToString("yyyy-MM-dd 23:59:59", CultureInfo.InvariantCulture)).Append(',')
              .Append(day.ActiveSeconds).Append(',')
              .Append("1.00").Append(',')
              .Append(day.Score).Append(',')
              .Append(day.DeepFocusMinutes).Append(',')
              .Append(day.DeepBlocksCount).Append(',')
              .Append(day.InterruptionsCount).Append(',')
              .Append(day.ContextSwitchesCount).Append(',')
              .Append(day.AverageRecoverySeconds.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
              .Append(day.GoalMet ? "Yes" : "No").Append(',')
              .Append("\"\",")
              .AppendLine("\"\"");
        }

        foreach (var s in sessions)
        {
            double weight = s.IsIdle ? 0.0 : FocusAnalyticsService.ResolveWeight(s.CategoryName, weights);
            sb.Append("Session").Append(',')
              .Append(s.StartTimeLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(',')
              .Append(EscapeCsv(s.ProcessName)).Append(',')
              .Append(EscapeCsv(s.ApplicationName)).Append(',')
              .Append(EscapeCsv(s.CategoryName)).Append(',')
              .Append(s.StartTimeLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.EndTimeLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)).Append(',')
              .Append(s.DurationSeconds).Append(',')
              .Append(weight.ToString("F2", CultureInfo.InvariantCulture)).Append(',')
              .Append(focus.FocusScore).Append(',')
              .Append("0,0,0,0,0.0,")
              .Append(focus.DailyGoalReachedToday ? "Yes" : "No").Append(',')
              .Append(EscapeCsv(s.ResolvedTabIdentifier)).Append(',')
              .AppendLine(EscapeCsv(s.WindowTitle ?? string.Empty));
        }

        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct).ConfigureAwait(false);
    }

    public async Task<bool> DispatchReportAsync(
        UsageReportDocument report,
        bool showNotification,
        bool sendWebhook,
        bool sendEmail,
        CancellationToken ct = default)
    {
        var settings = _settingsService.Current;
        bool anyDelivered = false;

        try
        {
            var reportsDir = Path.Combine(settings.StorageDirectory, "Reports");
            Directory.CreateDirectory(reportsDir);
            var safeKind = string.Concat(report.Kind.Where(char.IsLetterOrDigit));
            if (string.IsNullOrWhiteSpace(safeKind)) safeKind = "Report";
            var path = Path.Combine(reportsDir, $"{safeKind}-{DateTime.Now:yyyyMMdd-HHmmss}.md");
            await File.WriteAllTextAsync(path, report.MarkdownContent, Encoding.UTF8, ct).ConfigureAwait(false);
            report.SavedFilePath = path;
            anyDelivered = true;
        }
        catch (Exception ex)
        {
            _logger.Warning(nameof(UsageReportService), $"No se pudo guardar archivo de reporte automático: {ex.Message}");
        }

        if (showNotification && settings.EnableNotifications && !SecurityGuard.IsInQuietHours(settings, DateTime.Now))
        {
            if (_securityGuard.TryAcquireNotificationSlot(settings.MaxNotificationsPerHour, DateTime.UtcNow))
            {
                var shortBody = report.PlainTextSummary.Replace(Environment.NewLine, " · ");
                if (shortBody.Length > 180) shortBody = shortBody[..177] + "...";
                _notificationService.ShowNotification($"ChronoRule · {report.Title}", shortBody);
                anyDelivered = true;
            }
        }

        if (sendWebhook && !string.IsNullOrWhiteSpace(settings.DefaultWebhookUrl))
        {
            var urlCheck = _securityGuard.ValidateUrl(settings.DefaultWebhookUrl);
            if (urlCheck.IsValid)
            {
                try
                {
                    var payload = JsonSerializer.Serialize(new
                    {
                        kind = report.Kind,
                        title = report.Title,
                        generatedAt = report.GeneratedAtLocal,
                        summary = report.PlainTextSummary
                    });
                    using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using var resp = await SharedHttp.PostAsync(settings.DefaultWebhookUrl.Trim(), content, ct).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode) anyDelivered = true;
                }
                catch (Exception ex)
                {
                    _logger.Warning(nameof(UsageReportService), $"Webhook de reporte automático falló: {ex.Message}");
                }
            }
        }

        if (sendEmail && !string.IsNullOrWhiteSpace(settings.AutoReportRecipientEmail) && settings.AutoReportRecipientEmail.Contains('@'))
        {
            try
            {
                var to = settings.AutoReportRecipientEmail.Trim();
                if (string.IsNullOrWhiteSpace(settings.SmtpHost))
                {
                    var outboxDir = Path.Combine(settings.StorageDirectory, "Outbox");
                    Directory.CreateDirectory(outboxDir);
                    var draftPath = Path.Combine(outboxDir, $"auto-report-{DateTime.Now:yyyyMMdd-HHmmss}.eml");
                    var eml = $"To: {to}\r\nSubject: ChronoRule - {report.Title}\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n{report.PlainTextSummary}\r\n";
                    await File.WriteAllTextAsync(draftPath, eml, ct).ConfigureAwait(false);
                    anyDelivered = true;
                }
                else
                {
                    var fromAddress = string.IsNullOrWhiteSpace(settings.SmtpFromEmail)
                        ? (string.IsNullOrWhiteSpace(settings.SmtpUsername) ? "chronorule@localhost" : settings.SmtpUsername)
                        : settings.SmtpFromEmail;

                    using var message = new MailMessage(fromAddress, to, $"ChronoRule - {report.Title}", report.PlainTextSummary);
                    using var client = new SmtpClient(settings.SmtpHost.Trim(), Math.Clamp(settings.SmtpPort, 1, 65535))
                    {
                        EnableSsl = settings.SmtpUseSsl,
                        Timeout = 15000
                    };

                    var envPass = Environment.GetEnvironmentVariable("CHRONORULE_SMTP_PASSWORD");
                    if (!string.IsNullOrWhiteSpace(settings.SmtpUsername) && !string.IsNullOrWhiteSpace(envPass))
                    {
                        client.Credentials = new NetworkCredential(settings.SmtpUsername.Trim(), envPass);
                    }

                    await client.SendMailAsync(message, ct).ConfigureAwait(false);
                    anyDelivered = true;
                }
            }
            catch (Exception ex)
            {
                _logger.Warning(nameof(UsageReportService), $"Envío de correo de reporte automático falló: {ex.Message}");
            }
        }

        return anyDelivered;
    }

    public async Task<int> CheckAndDispatchScheduledReportsAsync(DateTime nowLocal, CancellationToken ct = default)
    {
        var settings = _settingsService.Current;
        if (!settings.AutoDailyReportEnabled && !settings.AutoWeeklyReportEnabled)
        {
            return 0;
        }

        int sentCount = 0;
        bool settingsDirty = false;
        var updated = settings.Clone();

        if (settings.AutoDailyReportEnabled)
        {
            var todayKey = nowLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (!string.Equals(settings.LastAutoDailyReportDate, todayKey, StringComparison.Ordinal) &&
                TimeSpan.TryParse(settings.AutoDailyReportTime, out var targetTime) &&
                nowLocal.TimeOfDay >= targetTime)
            {
                var dailyReport = await BuildReportAsync(nowLocal.Date, nowLocal.Date, "Daily", ct: ct).ConfigureAwait(false);
                await DispatchReportAsync(
                    dailyReport,
                    settings.AutoReportShowNotification,
                    settings.AutoReportSendWebhook,
                    settings.AutoReportSendEmail,
                    ct).ConfigureAwait(false);

                updated.LastAutoDailyReportDate = todayKey;
                settingsDirty = true;
                sentCount++;
            }
        }

        if (settings.AutoWeeklyReportEnabled && nowLocal.DayOfWeek == settings.AutoWeeklyReportDay)
        {
            int weekNum = ISOWeek.GetWeekOfYear(nowLocal.Date);
            int isoYear = ISOWeek.GetYear(nowLocal.Date);
            string weekKey = $"{isoYear}-W{weekNum:D2}";

            bool timeReached = !TimeSpan.TryParse(settings.AutoDailyReportTime, out var targetTime) || nowLocal.TimeOfDay >= targetTime;
            if (timeReached && !string.Equals(settings.LastAutoWeeklyReportWeekKey, weekKey, StringComparison.Ordinal))
            {
                var weekStart = nowLocal.Date.AddDays(-6);
                var weeklyReport = await BuildReportAsync(weekStart, nowLocal.Date, "Weekly", ct: ct).ConfigureAwait(false);
                await DispatchReportAsync(
                    weeklyReport,
                    settings.AutoReportShowNotification,
                    settings.AutoReportSendWebhook,
                    settings.AutoReportSendEmail,
                    ct).ConfigureAwait(false);

                updated.LastAutoWeeklyReportWeekKey = weekKey;
                settingsDirty = true;
                sentCount++;
            }
        }

        if (settingsDirty)
        {
            await _settingsService.SaveAsync(updated, ct).ConfigureAwait(false);
        }

        return sentCount;
    }

    private static string BuildHtmlDocument(
        string title,
        FocusQualitySummary focus,
        long totalIdleSeconds,
        IReadOnlyList<CategoryUsageStat> cats,
        IReadOnlyList<AppUsageStat> apps,
        IReadOnlyList<UsageInsight> insights)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<!DOCTYPE html><html lang=\"es\"><head><meta charset=\"utf-8\" />");
        sb.AppendLine($"<title>ChronoRule — {WebUtility.HtmlEncode(title)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("body{font-family:'Segoe UI',Arial,sans-serif;background:#0f172a;color:#f1f5f9;margin:0;padding:28px;}");
        sb.AppendLine(".wrap{max-width:920px;margin:0 auto;}");
        sb.AppendLine(".card{background:#1e293b;border:1px solid #334155;border-radius:12px;padding:18px;margin-bottom:16px;}");
        sb.AppendLine(".grid{display:grid;grid-template-columns:repeat(4,1fr);gap:12px;margin-bottom:16px;}");
        sb.AppendLine(".kpi{font-size:24px;font-weight:700;color:#818cf8;margin-top:4px;}");
        sb.AppendLine("table{width:100%;border-collapse:collapse;}th,td{text-align:left;padding:8px;border-bottom:1px solid #334155;font-size:13px;}");
        sb.AppendLine(".muted{color:#94a3b8;font-size:12px;}");
        sb.AppendLine("</style></head><body><div class=\"wrap\">");
        sb.AppendLine($"<h1>ChronoRule — {WebUtility.HtmlEncode(title)}</h1>");
        sb.AppendLine($"<p class=\"muted\">{WebUtility.HtmlEncode(LocalizationManager.Get("Rep_GeneratedAt"))}: {DateTime.Now:yyyy-MM-dd HH:mm}</p>");
        sb.AppendLine("<div class=\"grid\">");
        sb.AppendLine($"<div class=\"card\"><div class=\"muted\">{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_FocusScoreLabel"))}</div><div class=\"kpi\">{focus.FocusScore}/100</div></div>");
        sb.AppendLine($"<div class=\"card\"><div class=\"muted\">{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_KpiTotalActive"))}</div><div class=\"kpi\">{FormatDuration(focus.TotalActiveSeconds)}</div></div>");
        sb.AppendLine($"<div class=\"card\"><div class=\"muted\">{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_DeepBlocksLabel"))}</div><div class=\"kpi\">{focus.DeepBlocksCount} ({focus.DeepFocusMinutes}m)</div></div>");
        sb.AppendLine($"<div class=\"card\"><div class=\"muted\">{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_GoalStreakLabel"))}</div><div class=\"kpi\">{focus.CurrentGoalStreakDays}d</div></div>");
        sb.AppendLine("</div>");

        sb.AppendLine($"<div class=\"card\"><h3>{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_FocusQualityTitle"))}</h3>");
        sb.AppendLine($"<p>{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_KpiTotalIdle"))}: <strong>{FormatDuration(totalIdleSeconds)}</strong> · ");
        sb.AppendLine($"{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_InterruptionsLabel"))}: <strong>{focus.InterruptionsCount}</strong> · ");
        sb.AppendLine($"{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_ContextSwitchesLabel"))}: <strong>{focus.ContextSwitchesCount}</strong> · ");
        sb.AppendLine($"{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_RecoveryTimeLabel"))}: <strong>{focus.AverageRecoverySeconds:F0}s</strong></p></div>");

        if (cats.Count > 0)
        {
            sb.AppendLine($"<div class=\"card\"><h3>{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_CategoryDistTitle"))}</h3><table>");
            foreach (var c in cats)
            {
                sb.AppendLine($"<tr><td>{WebUtility.HtmlEncode(c.CategoryName)}</td><td>{FormatDuration(c.TotalSeconds)}</td><td>{c.Percentage:F1}%</td></tr>");
            }
            sb.AppendLine("</table></div>");
        }

        if (apps.Count > 0)
        {
            sb.AppendLine($"<div class=\"card\"><h3>{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_TimePerAppTitle"))}</h3><table>");
            foreach (var a in apps)
            {
                sb.AppendLine($"<tr><td>{WebUtility.HtmlEncode(a.ApplicationName)}</td><td>{WebUtility.HtmlEncode(a.CategoryName)}</td><td>{FormatDuration(a.TotalSeconds)}</td><td>{a.Percentage:F1}%</td></tr>");
            }
            sb.AppendLine("</table></div>");
        }

        if (insights.Count > 0)
        {
            sb.AppendLine($"<div class=\"card\"><h3>{WebUtility.HtmlEncode(LocalizationManager.Get("Stat_InsightsTitle"))}</h3><ul>");
            foreach (var i in insights)
            {
                sb.AppendLine($"<li><strong>{WebUtility.HtmlEncode(i.Title)}</strong> — {WebUtility.HtmlEncode(i.Description)}</li>");
            }
            sb.AppendLine("</ul></div>");
        }

        sb.AppendLine("</div></body></html>");
        return sb.ToString();
    }

    private static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        var safe = value.StartsWith('=') || value.StartsWith('+') || value.StartsWith('-') || value.StartsWith('@')
            ? "'" + value
            : value;
        return "\"" + safe.Replace("\"", "\"\"") + "\"";
    }

    private static string FormatDuration(long totalSeconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}h {ts.Minutes:D2}m"
            : $"{ts.Minutes}m {ts.Seconds:D2}s";
    }
}
