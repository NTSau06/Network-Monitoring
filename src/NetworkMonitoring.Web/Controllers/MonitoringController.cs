using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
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
    private readonly IRemoteAgentStore _agentStore;
    private readonly MonitoringBackgroundService _worker;
    private readonly MonitoringOptions _options;

    public MonitoringController(
        IDataStore store,
        INetworkInterfaceService interfaceService,
        INetworkProbeService probeService,
        ILanDiscoveryService lanDiscoveryService,
        IRemoteAgentStore agentStore,
        MonitoringBackgroundService worker,
        IOptions<MonitoringOptions> options)
    {
        _store = store;
        _interfaceService = interfaceService;
        _probeService = probeService;
        _lanDiscoveryService = lanDiscoveryService;
        _agentStore = agentStore;
        _worker = worker;
        _options = options.Value;
    }

    [HttpGet("summary")]
    public ActionResult<DashboardSummary> GetSummary()
    {
        var devices = _store.GetDevices().ToList();
        var alerts = _store.GetAlerts(unacknowledgedOnly: false, limit: 25).ToList();
        var interfaces = _interfaceService.GetInterfaceStats().ToList();
        var agents = _agentStore.GetAgents().ToList();

        var latencySamples = devices
            .Where(d => d.LastLatencyMs.HasValue)
            .Select(d => d.LastLatencyMs!.Value)
            .ToList();

        var jitterSamples = devices
            .Where(d => d.LastJitterMs.HasValue)
            .Select(d => d.LastJitterMs!.Value)
            .ToList();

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
            CheckIntervalSeconds = _options.CheckIntervalSeconds,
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
    public ActionResult<IReadOnlyList<AlertEvent>> GetAlerts([FromQuery] bool unacknowledgedOnly = false, [FromQuery] int limit = 50)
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
}
