namespace NetworkMonitoring.Web.Models;

public class LanDiscoveredDevice
{
    public string IpAddress { get; set; } = string.Empty;
    public string MacAddress { get; set; } = "-";
    public string Hostname { get; set; } = "-";
    public double LatencyMs { get; set; }
    public double JitterMs { get; set; }
    public double PacketLossPercent { get; set; }
    public string QualityLabel { get; set; } = "Tốt";
    public bool IsGateway { get; set; }
    public bool IsLocalHost { get; set; }
    public bool AlreadyMonitored { get; set; }
    public DateTime DiscoveredAtUtc { get; set; } = DateTime.UtcNow;
}

public class LanScanResult
{
    public string SubnetPrefix { get; set; } = string.Empty;
    public string LocalIp { get; set; } = string.Empty;
    public string? GatewayIp { get; set; }
    public int ScannedHostsCount { get; set; }
    public int OnlineHostsCount { get; set; }
    public double DurationSeconds { get; set; }
    public DateTime CompletedAtUtc { get; set; } = DateTime.UtcNow;
    public List<LanDiscoveredDevice> Devices { get; set; } = new();
}
