using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class MonitoringController : ControllerBase
{
    private readonly IDataStore _store;
    private readonly INetworkInterfaceService _interfaceService;
    private readonly INetworkProbeService _probeService;
    private readonly ILanDiscoveryService _lanDiscoveryService;
    private readonly INetworkToolsService _toolsService;
    private readonly ISettingsService _settingsService;
    private readonly AlertService _alertService;
    private readonly IRealtimeBroadcaster _broadcaster;
    private readonly IAuditLogService _auditLog;
    private readonly MonitoringBackgroundService _worker;

    public MonitoringController(
        IDataStore store,
        INetworkInterfaceService interfaceService,
        INetworkProbeService probeService,
        ILanDiscoveryService lanDiscoveryService,
        INetworkToolsService toolsService,
        ISettingsService settingsService,
        AlertService alertService,
        IRealtimeBroadcaster broadcaster,
        IAuditLogService auditLog,
        MonitoringBackgroundService worker)
    {
        _store = store;
        _interfaceService = interfaceService;
        _probeService = probeService;
        _lanDiscoveryService = lanDiscoveryService;
        _toolsService = toolsService;
        _settingsService = settingsService;
        _alertService = alertService;
        _broadcaster = broadcaster;
        _auditLog = auditLog;
        _worker = worker;
    }

    [HttpGet("summary")]
    public ActionResult<DashboardSummary> GetSummary() => Ok(_broadcaster.BuildSummary());

    [HttpGet("interfaces")]
    public ActionResult<IReadOnlyList<NetworkInterfaceStat>> GetInterfaces() => Ok(_interfaceService.GetInterfaceStats());

    [HttpGet("alerts")]
    public ActionResult<IReadOnlyList<AlertEvent>> GetAlerts([FromQuery] bool unacknowledgedOnly = false, [FromQuery] int limit = 100) =>
        Ok(_store.GetAlerts(unacknowledgedOnly, limit));

    [HttpPost("alerts/{id}/ack")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AcknowledgeAlert(string id, CancellationToken ct)
    {
        if (!_store.AcknowledgeAlert(id)) return NotFound();
        LogAudit("ACK_ALERT", id, "Xác nhận xử lý cảnh báo");
        await _broadcaster.BroadcastSummaryAsync(ct);
        return Ok(new { acknowledged = true });
    }

    [HttpPost("alerts/ack-all")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> AcknowledgeAll(CancellationToken ct)
    {
        var count = _store.AcknowledgeAllAlerts();
        LogAudit("ACK_ALL_ALERTS", "Alerts", $"Xác nhận toàn bộ {count} cảnh báo");
        await _broadcaster.BroadcastSummaryAsync(ct);
        return Ok(new { acknowledgedCount = count });
    }

    [HttpPost("sweep")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> TriggerSweep(CancellationToken ct)
    {
        LogAudit("MANUAL_SWEEP", "All Devices", "Kích hoạt quét thủ công toàn bộ thiết bị");
        await _worker.RunMonitoringSweepAsync(ct);
        return Ok(new { message = "Monitoring sweep completed", timestampUtc = DateTime.UtcNow });
    }

    [HttpPost("probe")]
    public async Task<ActionResult<CheckResult>> QuickProbe([FromBody] QuickProbeRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host)) return BadRequest(new { message = "Host is required." });

        var tempDevice = new Device
        {
            Id = "quick-probe",
            Name = request.Host,
            Host = request.Host.Trim(),
            Protocol = request.Protocol,
            Port = request.Port,
            HttpPath = request.HttpPath,
            LatencyWarningMs = 150,
            TimeoutMs = Math.Clamp(request.TimeoutMs, 500, 10000),
            PingCount = Math.Clamp(request.PingCount <= 0 ? 4 : request.PingCount, 1, 10)
        };

        return Ok(await _probeService.ProbeAsync(tempDevice, ct));
    }

    [HttpPost("lan-scan")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<LanScanResult>> ScanLan([FromQuery] string? subnet = null, CancellationToken ct = default)
    {
        var result = await _lanDiscoveryService.ScanSubnetAsync(subnet, ct);
        LogAudit("LAN_SCAN", result.SubnetPrefix, $"Phát hiện {result.OnlineHostsCount} thiết bị trong {result.DurationSeconds}s");
        return Ok(result);
    }

    [HttpGet("lan-scan/last")]
    public ActionResult<LanScanResult> GetLastLanScan()
    {
        var last = _lanDiscoveryService.GetLastScanResult();
        return last is null ? NoContent() : Ok(last);
    }

    [HttpPost("port-scan")]
    public async Task<ActionResult<PortScanResult>> ScanPorts([FromBody] PortScanRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host)) return BadRequest(new { message = "Host is required." });
        return Ok(await _toolsService.ScanPortsAsync(request, ct));
    }

    [HttpPost("dns-ssl")]
    public async Task<ActionResult<DnsSslInspectResult>> InspectDnsAndSsl([FromBody] DnsSslInspectRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host)) return BadRequest(new { message = "Host is required." });
        return Ok(await _toolsService.InspectDnsAndSslAsync(request, ct));
    }

    [HttpPost("traceroute")]
    public async Task<ActionResult<TracerouteResult>> Traceroute([FromBody] TracerouteRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host)) return BadRequest(new { message = "Host is required." });
        return Ok(await _toolsService.TracerouteAsync(request, ct));
    }

    [HttpPost("geoip")]
    public async Task<ActionResult<GeoIpResult>> GeoIp([FromBody] GeoIpRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host)) return BadRequest(new { message = "Host is required." });
        return Ok(await _toolsService.LookupGeoIpAsync(request, ct));
    }

    [HttpGet("settings")]
    [Authorize(Roles = "Admin")]
    public ActionResult<RuntimeSettings> GetSettings() => Ok(_settingsService.GetSettings());

    [HttpPut("settings")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<RuntimeSettings>> UpdateSettings([FromBody] RuntimeSettings settings, CancellationToken ct)
    {
        var saved = _settingsService.UpdateSettings(settings);
        LogAudit("UPDATE_SETTINGS", "System", $"Interval={saved.CheckIntervalSeconds}s, Webhook={saved.WebhookEnabled}, Telegram={saved.TelegramEnabled}");
        await _broadcaster.BroadcastSummaryAsync(ct);
        return Ok(saved);
    }

    [HttpPost("settings/test-webhook")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> TestWebhook([FromBody] RuntimeSettings payload, CancellationToken ct)
    {
        var url = !string.IsNullOrWhiteSpace(payload.WebhookUrl) ? payload.WebhookUrl : _settingsService.GetSettings().WebhookUrl;
        var (ok, message) = await _alertService.TestWebhookAsync(url, ct);
        return ok ? Ok(new { ok, message }) : BadRequest(new { ok, message });
    }

    [HttpPost("settings/test-telegram")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> TestTelegram([FromBody] RuntimeSettings payload, CancellationToken ct)
    {
        var current = _settingsService.GetSettings();
        var token = !string.IsNullOrWhiteSpace(payload.TelegramBotToken) ? payload.TelegramBotToken : current.TelegramBotToken;
        var chatId = !string.IsNullOrWhiteSpace(payload.TelegramChatId) ? payload.TelegramChatId : current.TelegramChatId;
        var (ok, message) = await _alertService.TestTelegramAsync(token, chatId, ct);
        return ok ? Ok(new { ok, message }) : BadRequest(new { ok, message });
    }

    [HttpGet("export/devices.csv")]
    public IActionResult ExportDevicesCsv()
    {
        var devices = _store.GetDevices();
        var sb = new StringBuilder();
        sb.AppendLine("ID,TenThietBi,Nhom,Host,ResolvedIP,GiaoThuc,Cong,KichHoat,TrangThai,DoTreTB_ms,Min_ms,Max_ms,Jitter_ms,MatGoi_Pct,DoMuot,Uptime_Pct,LanKiemTraCuoi_UTC,GhiChu");
        foreach (var d in devices)
        {
            sb.AppendLine(string.Join(",",
                Csv(d.Id), Csv(d.Name), Csv(d.Group), Csv(d.Host), Csv(d.ResolvedIp),
                Csv(d.Protocol.ToString()), Csv(d.Port?.ToString()), Csv(d.Enabled ? "Active" : "Paused"),
                Csv(d.Status.ToString()), Csv(d.LastLatencyMs?.ToString("0.##")),
                Csv(d.LastMinLatencyMs?.ToString("0.##")), Csv(d.LastMaxLatencyMs?.ToString("0.##")),
                Csv(d.LastJitterMs?.ToString("0.##")), Csv(d.LastPacketLossPercent.ToString("0.#")),
                Csv(d.QualityLabel), Csv(d.UptimePercent.ToString("0.##")),
                Csv(d.LastCheckedUtc?.ToString("yyyy-MM-dd HH:mm:ss")), Csv(d.LastMessage)));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"netpulse-devices-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    [HttpGet("export/alerts.csv")]
    public IActionResult ExportAlertsCsv()
    {
        var alerts = _store.GetAlerts(unacknowledgedOnly: false, limit: 200);
        var sb = new StringBuilder();
        sb.AppendLine("ID,ThoiGian_UTC,MucDo,ThietBi,Host,TieuDe,NoiDung,DaXacNhan,ThoiGianXacNhan_UTC");
        foreach (var a in alerts)
        {
            sb.AppendLine(string.Join(",",
                Csv(a.Id), Csv(a.CreatedAtUtc.ToString("yyyy-MM-dd HH:mm:ss")),
                Csv(a.Severity.ToString()), Csv(a.DeviceName), Csv(a.Host),
                Csv(a.Title), Csv(a.Message), Csv(a.Acknowledged ? "Yes" : "No"),
                Csv(a.AcknowledgedAtUtc?.ToString("yyyy-MM-dd HH:mm:ss"))));
        }

        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv; charset=utf-8", $"netpulse-alerts-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv");
    }

    private static string Csv(string? val) => string.IsNullOrEmpty(val) ? "\"\"" : "\"" + val.Replace("\"", "\"\"") + "\"";

    private void LogAudit(string action, string target, string details)
    {
        var user = User.FindFirstValue(ClaimTypes.Name) ?? "admin";
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "Admin";
        var ip = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "-";
        _auditLog.Log(user, role, action, target, details, ip);
    }
}
