using Microsoft.AspNetCore.SignalR;
using NetworkMonitoring.Web.Hubs;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface IRealtimeBroadcaster
{
    DashboardSummary BuildSummary();
    Task BroadcastSummaryAsync(CancellationToken ct = default);
    Task BroadcastAlertAsync(AlertEvent alert, CancellationToken ct = default);
}

public class RealtimeBroadcaster : IRealtimeBroadcaster
{
    private readonly IDataStore _store;
    private readonly INetworkInterfaceService _interfaceService;
    private readonly IRemoteAgentStore _agentStore;
    private readonly ISettingsService _settingsService;
    private readonly IHubContext<MonitoringHub> _hubContext;

    public RealtimeBroadcaster(
        IDataStore store,
        INetworkInterfaceService interfaceService,
        IRemoteAgentStore agentStore,
        ISettingsService settingsService,
        IHubContext<MonitoringHub> hubContext)
    {
        _store = store;
        _interfaceService = interfaceService;
        _agentStore = agentStore;
        _settingsService = settingsService;
        _hubContext = hubContext;
    }

    public DashboardSummary BuildSummary()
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

        return new DashboardSummary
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
    }

    public async Task BroadcastSummaryAsync(CancellationToken ct = default)
    {
        try
        {
            var summary = BuildSummary();
            await _hubContext.Clients.All.SendAsync("SummaryUpdated", summary, ct);
        }
        catch
        {
            // Never let real-time broadcast errors disrupt monitoring sweeps
        }
    }

    public async Task BroadcastAlertAsync(AlertEvent alert, CancellationToken ct = default)
    {
        try
        {
            await _hubContext.Clients.All.SendAsync("AlertTriggered", alert, ct);
        }
        catch { }
    }
}
