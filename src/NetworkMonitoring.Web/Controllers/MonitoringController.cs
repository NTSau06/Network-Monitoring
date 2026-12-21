using System.Text;
using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MonitoringController : ControllerBase
{
    private readonly IDataStore _store;
    private readonly INetworkInterfaceService _interfaceService;
    private readonly INetworkProbeService _probeService;
    private readonly ILanDiscoveryService _lanDiscoveryService;
    private readonly INetworkToolsService _toolsService;
    private readonly IRemoteAgentStore _agentStore;
    private readonly ISettingsService _settingsService;
    private readonly AlertService _alertService;
    private readonly MonitoringBackgroundService _worker;

    public MonitoringController(
        IDataStore store,
        INetworkInterfaceService interfaceService,
        INetworkProbeService probeService,
        ILanDiscoveryService lanDiscoveryService,
        INetworkToolsService toolsService,
        IRemoteAgentStore agentStore,
        ISettingsService settingsService,
        AlertService alertService,
        MonitoringBackgroundService worker)
    {
        _store = store;
        _interfaceService = interfaceService;
        _probeService = probeService;
        _lanDiscoveryService = lanDiscoveryService;
        _toolsService = toolsService;
        _agentStore = agentStore;
        _settingsService = settingsService;
        _alertService = alertService;
        _worker = worker;
    }

    [HttpGet("summary")]
    public ActionResult<DashboardSummary> GetSummary()
    {
        var devices = _store.GetDevices().ToList();
        var alerts = _store.GetAlerts(unacknowledgedOnly: false, limit: 50).ToList();
        var interfaces = _interfaceService.GetInterfaceStats().ToList();
        var agents = _agentStore.GetAgents().ToList();
        var settings = _settingsService.GetSettings();

        var latencySamples = devices
            .Where(d => d.Enabled && d.LastLatencyMs.HasValue)
            .Select(d => d.LastLatencyMs!.Value)
            .ToList();

        var jitterSamples = devices
            .Where(d => d.Enabled && d.LastJitterMs.HasValue)
            .Select(d => d.LastJitterMs!.Value)
            .ToList();

        var enabledDevices = devices.Where(d => d.Enabled).ToList();
        var avgUptime = enabledDevices.Count > 0
            ? Math.Round(enabledDevices.Average(d => d.UptimePercent), 2)
            : 100.0;

        var isCloudMode = string.Equals(
            Environment.GetEnvironmentVariable("CLOUD_MODE"),
            "true",
            StringComparison.OrdinalIgnoreCase);

        var summary = new DashboardSummary
        {
            TotalDevices = devices.Count,
            OnlineCount = devices.Count(d => d.Status == DeviceStatus.Online),
            WarningCount = devices.Count(d => d.Status == DeviceStatus.Warning),
            OfflineCount = devices.Count(d => d.Status == DeviceStatus.Offline),
            UnknownCount = devices.Count(d => d.Status == DeviceStatus.Unknown),
            ActiveAlertsCount = alerts.Count(a => !a.Acknowledged),
            OnlineAgentsCount = agents.Count(a => a.IsOnline),
            TotalAgentsCount = agents.Count,
            AverageLatencyMs = latencySamples.Count > 0 ? Math.Round(latencySamples.Average(), 2) : 0,
            AverageJitterMs = jitterSamples.Count > 0 ? Math.Round(jitterSamples.Average(), 2) : 0,
            AverageUptimePercent = avgUptime,
            CloudMode = isCloudMode,
            CheckIntervalSeconds = settings.CheckIntervalSeconds,
            ServerTimeUtc = DateTime.UtcNow,
            Devices = devices,
            RecentAlerts = alerts,
            Interfaces = interfaces,
            RemoteAgents = agents
        };

        return Ok(summary);
    }

    [HttpGet("interfaces")]
    public ActionResult<IReadOnlyList<NetworkInterfaceStat>> GetInterfaces()
    {
        return Ok(_interfaceService.GetInterfaceStats());
    }

    [HttpGet("alerts")]
    public ActionResult<IReadOnlyList<AlertEvent>> GetAlerts([FromQuery] bool unacknowledgedOnly = false, [FromQuery] int limit = 100)
    {
        return Ok(_store.GetAlerts(unacknowledgedOnly, limit));
    }

    [HttpPost("alerts/{id}/ack")]
    public IActionResult AcknowledgeAlert(string id)
    {
        return _store.AcknowledgeAlert(id) ? Ok(new { acknowledged = true }) : NotFound();
    }

    [HttpPost("alerts/ack-all")]
    public IActionResult AcknowledgeAll()
    {
        var count = _store.AcknowledgeAllAlerts();
        return Ok(new { acknowledgedCount = count });
    }

    [HttpPost("sweep")]
    public async Task<IActionResult> TriggerSweep(CancellationToken ct)
    {
        await _worker.RunMonitoringSweepAsync(ct);
        return Ok(new { message = "Monitoring sweep completed", timestampUtc = DateTime.UtcNow });
    }

    [HttpPost("probe")]
    public async Task<ActionResult<CheckResult>> QuickProbe([FromBody] QuickProbeRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host))
        {
            return BadRequest(new { message = "Host is required." });
        }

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

        var result = await _probeService.ProbeAsync(tempDevice, ct);
        return Ok(result);
    }

    [HttpPost("lan-scan")]
    public async Task<ActionResult<LanScanResult>> ScanLan([FromQuery] string? subnet = null, CancellationToken ct = default)
    {
        var result = await _lanDiscoveryService.ScanSubnetAsync(subnet, ct);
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
        if (string.IsNullOrWhiteSpace(request.Host))
        {
            return BadRequest(new { message = "Host is required." });
        }
        var result = await _toolsService.ScanPortsAsync(request, ct);
        return Ok(result);
    }

    [HttpPost("dns-ssl")]
    public async Task<ActionResult<DnsSslInspectResult>> InspectDnsAndSsl([FromBody] DnsSslInspectRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Host))
        {
            return BadRequest(new { message = "Host is required." });
        }
        var result = await _toolsService.InspectDnsAndSslAsync(request, ct);
        return Ok(result);
    }

    [HttpGet("settings")]
    public ActionResult<RuntimeSettings> GetSettings()
    {
        return Ok(_settingsService.GetSettings());
    }

    [HttpPut("settings")]
    public ActionResult<RuntimeSettings> UpdateSettings([FromBody] RuntimeSettings settings)
    {
        return Ok(_settingsService.UpdateSettings(settings));
    }

    [HttpPost("settings/test-webhook")]
    public async Task<IActionResult> TestWebhook([FromBody] RuntimeSettings payload, CancellationToken ct)
    {
        var url = !string.IsNullOrWhiteSpace(payload.WebhookUrl)
            ? payload.WebhookUrl
            : _settingsService.GetSettings().WebhookUrl;

        var (ok, message) = await _alertService.TestWebhookAsync(url, ct);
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

    private static string Csv(string? val)
    {
        if (string.IsNullOrEmpty(val)) return "\"\"";
        return "\"" + val.Replace("\"", "\"\"") + "\"";
    }
}
