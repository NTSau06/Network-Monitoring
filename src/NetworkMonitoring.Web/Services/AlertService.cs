using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using NetworkMonitoring.Web.Hubs;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class AlertService
{
    private readonly IDataStore _store;
    private readonly ISettingsService _settingsService;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IHubContext<MonitoringHub> _hubContext;
    private readonly ILogger<AlertService> _logger;

    public AlertService(
        IDataStore store,
        ISettingsService settingsService,
        IHttpClientFactory httpClientFactory,
        IHubContext<MonitoringHub> hubContext,
        ILogger<AlertService> logger)
    {
        _store = store;
        _settingsService = settingsService;
        _httpClientFactory = httpClientFactory;
        _hubContext = hubContext;
        _logger = logger;
    }

    public AlertEvent? EvaluateTransition(Device previousState, CheckResult currentResult)
    {
        var prev = previousState.Status;
        var curr = currentResult.Status;

        if (curr == DeviceStatus.Offline && prev != DeviceStatus.Offline)
        {
            return CreateAlert(
                previousState.Id,
                previousState.Name,
                previousState.Host,
                AlertSeverity.Critical,
                $"Host Offline: {previousState.Name}",
                $"{previousState.Host} ({previousState.Protocol}) không phản hồi. Chi tiết: {currentResult.Message}");
        }

        if (curr == DeviceStatus.Warning && prev != DeviceStatus.Warning)
        {
            var reason = currentResult.PacketLossPercent > 0
                ? $"mất gói {currentResult.PacketLossPercent:0.#}%, độ trễ {currentResult.LatencyMs:0.##} ms, jitter {currentResult.JitterMs:0.##} ms"
                : currentResult.JitterMs is > 30
                    ? $"độ giật (Jitter) cao {currentResult.JitterMs:0.##} ms, độ trễ {currentResult.LatencyMs:0.##} ms"
                    : $"độ trễ cao {currentResult.LatencyMs:0.##} ms > ngưỡng {previousState.LatencyWarningMs} ms";

            return CreateAlert(
                previousState.Id,
                previousState.Name,
                previousState.Host,
                AlertSeverity.Warning,
                $"Network Degraded: {previousState.Name}",
                $"{previousState.Host} có dấu hiệu chập chờn ({reason}).");
        }

        if (curr == DeviceStatus.Online && (prev == DeviceStatus.Offline || prev == DeviceStatus.Warning))
        {
            return CreateAlert(
                previousState.Id,
                previousState.Name,
                previousState.Host,
                AlertSeverity.Info,
                $"Recovered: {previousState.Name}",
                $"{previousState.Host} đã khôi phục ổn định (RTT {currentResult.LatencyMs:0.##} ms, Jitter {currentResult.JitterMs ?? 0:0.##} ms).");
        }

        return null;
    }

    public AlertEvent CreateSystemAlert(string sourceId, string sourceName, string host, AlertSeverity severity, string title, string message)
    {
        return CreateAlert(sourceId, sourceName, host, severity, title, message);
    }

    public async Task<(bool Ok, string Message)> TestWebhookAsync(string webhookUrl, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(webhookUrl) || !Uri.TryCreate(webhookUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return (false, "Webhook URL không hợp lệ (cần bắt đầu bằng http:// hoặc https://).");
        }

        var testAlert = new AlertEvent
        {
            DeviceId = "test",
            DeviceName = "NetPulse System",
            Host = Environment.MachineName,
            Severity = AlertSeverity.Info,
            Title = "Test Webhook Notification",
            Message = "Kết nối Webhook từ NetPulse NOC v4.0 hoạt động thành công!"
        };

        return await SendWebhookInternalAsync(uri.ToString(), testAlert, ct);
    }

    public async Task<(bool Ok, string Message)> TestTelegramAsync(string botToken, string chatId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(botToken) || string.IsNullOrWhiteSpace(chatId))
        {
            return (false, "Vui lòng nhập đầy đủ Telegram Bot Token và Chat ID.");
        }

        var testAlert = new AlertEvent
        {
            DeviceId = "test-tg",
            DeviceName = "NetPulse NOC v4.0",
            Host = Environment.MachineName,
            Severity = AlertSeverity.Info,
            Title = "Test Telegram Bot Alert",
            Message = "Xin chào! Kênh cảnh báo Telegram Bot từ NetPulse Network Monitor đã kết nối thành công."
        };

        return await SendTelegramInternalAsync(botToken.Trim(), chatId.Trim(), testAlert, ct);
    }

    private AlertEvent CreateAlert(string deviceId, string deviceName, string host, AlertSeverity severity, string title, string message)
    {
        var alert = new AlertEvent
        {
            DeviceId = deviceId,
            DeviceName = deviceName,
            Host = host,
            Severity = severity,
            Title = title,
            Message = message,
            CreatedAtUtc = DateTime.UtcNow
        };

        _store.AddAlert(alert);
        _logger.LogInformation("[ALERT:{Severity}] {Title} - {Message}", severity, title, message);

        // Push real-time alert via SignalR
        _ = Task.Run(async () =>
        {
            try { await _hubContext.Clients.All.SendAsync("AlertTriggered", alert); } catch { }
        });

        var settings = _settingsService.GetSettings();
        var shouldSend = severity == AlertSeverity.Critical
            || (severity == AlertSeverity.Warning && settings.NotifyOnWarning)
            || (severity == AlertSeverity.Info && settings.NotifyOnRecovery);

        if (shouldSend)
        {
            if (settings.WebhookEnabled && !string.IsNullOrWhiteSpace(settings.WebhookUrl))
            {
                _ = Task.Run(() => SendWebhookInternalAsync(settings.WebhookUrl, alert, CancellationToken.None));
            }
            if (settings.TelegramEnabled && !string.IsNullOrWhiteSpace(settings.TelegramBotToken) && !string.IsNullOrWhiteSpace(settings.TelegramChatId))
            {
                _ = Task.Run(() => SendTelegramInternalAsync(settings.TelegramBotToken, settings.TelegramChatId, alert, CancellationToken.None));
            }
        }

        return alert;
    }

    private async Task<(bool Ok, string Message)> SendWebhookInternalAsync(string url, AlertEvent alert, CancellationToken ct)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("NetworkProbe");
            client.Timeout = TimeSpan.FromSeconds(5);

            var icon = alert.Severity switch
            {
                AlertSeverity.Critical => "🔴",
                AlertSeverity.Warning => "🟠",
                _ => "🟢"
            };
            var formatted = $"{icon} **[{alert.Severity}] {alert.Title}**\n{alert.Message}\nHost: `{alert.Host}` • UTC: {alert.CreatedAtUtc:yyyy-MM-dd HH:mm:ss}";

            var payload = new
            {
                content = formatted,
                text = formatted,
                severity = alert.Severity.ToString(),
                title = alert.Title,
                message = alert.Message,
                device = alert.DeviceName,
                host = alert.Host,
                timestampUtc = alert.CreatedAtUtc
            };

            using var res = await client.PostAsJsonAsync(url, payload, ct);
            if (res.IsSuccessStatusCode)
            {
                return (true, $"Gửi Webhook thành công (HTTP {(int)res.StatusCode}).");
            }
            return (false, $"Webhook trả về lỗi HTTP {(int)res.StatusCode} {res.ReasonPhrase}.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Webhook dispatch failed for {Url}", url);
            return (false, $"Lỗi gửi Webhook: {ex.GetBaseException().Message}");
        }
    }

    private async Task<(bool Ok, string Message)> SendTelegramInternalAsync(string botToken, string chatId, AlertEvent alert, CancellationToken ct)
    {
        try
        {
            var client = _httpClientFactory.CreateClient("NetworkProbe");
            client.Timeout = TimeSpan.FromSeconds(6);

            var icon = alert.Severity switch
            {
                AlertSeverity.Critical => "🔴",
                AlertSeverity.Warning => "🟠",
                _ => "🟢"
            };

            var text = $"{icon} [{alert.Severity}] {alert.Title}\n" +
                       $"{alert.Message}\n" +
                       $"Host: {alert.Host}\n" +
                       $"Thời gian (UTC): {alert.CreatedAtUtc:yyyy-MM-dd HH:mm:ss}";

            var url = $"https://api.telegram.org/bot{botToken}/sendMessage";
            using var res = await client.PostAsJsonAsync(url, new { chat_id = chatId, text }, ct);
            if (res.IsSuccessStatusCode)
            {
                return (true, "Gửi thông báo Telegram Bot thành công!");
            }
            var body = await res.Content.ReadAsStringAsync(ct);
            return (false, $"Telegram API lỗi HTTP {(int)res.StatusCode}: {body}");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Telegram dispatch failed");
            return (false, $"Lỗi gửi Telegram: {ex.GetBaseException().Message}");
        }
    }
}
