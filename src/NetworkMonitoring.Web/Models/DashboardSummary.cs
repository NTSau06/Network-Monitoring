namespace NetworkMonitoring.Web.Models;

public class NetworkInterfaceStat
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string InterfaceType { get; set; } = string.Empty;
    public string OperationalStatus { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
    public string MacAddress { get; set; } = "-";
    public long LinkSpeedMbps { get; set; }
    public long TotalBytesReceived { get; set; }
    public long TotalBytesSent { get; set; }
    public double RxKBps { get; set; }
    public double TxKBps { get; set; }
    public long UnicastPacketsReceived { get; set; }
    public long UnicastPacketsSent { get; set; }
    public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;
}

public class DashboardSummary
{
    public int TotalDevices { get; set; }
    public int OnlineCount { get; set; }
    public int WarningCount { get; set; }
    public int OfflineCount { get; set; }
    public int UnknownCount { get; set; }
    public int ActiveAlertsCount { get; set; }
    public int OnlineAgentsCount { get; set; }
    public int TotalAgentsCount { get; set; }
    public double AverageLatencyMs { get; set; }
    public double AverageJitterMs { get; set; }
    public double AverageUptimePercent { get; set; }
    public bool CloudMode { get; set; }
    public int CheckIntervalSeconds { get; set; }
    public DateTime ServerTimeUtc { get; set; } = DateTime.UtcNow;
    public List<Device> Devices { get; set; } = new();
    public List<AlertEvent> RecentAlerts { get; set; } = new();
    public List<NetworkInterfaceStat> Interfaces { get; set; } = new();
    public List<RemoteAgentNode> RemoteAgents { get; set; } = new();
}
