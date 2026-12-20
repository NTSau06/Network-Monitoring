using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class AlertService
{
    private readonly IDataStore _store;
    private readonly ILogger<AlertService> _logger;

    public AlertService(IDataStore store, ILogger<AlertService> logger)
    {
        _store = store;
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
        return alert;
    }
}
