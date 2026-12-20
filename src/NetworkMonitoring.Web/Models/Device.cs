using System.Text.Json.Serialization;

namespace NetworkMonitoring.Web.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MonitorProtocol
{
    ICMP,
    TCP,
    HTTP
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DeviceStatus
{
    Unknown,
    Online,
    Warning,
    Offline
}

public class Device
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public string Group { get; set; } = "General";
    public MonitorProtocol Protocol { get; set; } = MonitorProtocol.ICMP;
    public int? Port { get; set; }
    public string? HttpPath { get; set; }
    public int LatencyWarningMs { get; set; } = 150;
    public int TimeoutMs { get; set; } = 3000;
    public int PingCount { get; set; } = 4;
    public bool Enabled { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    // Runtime state fields updated on every check
    public DeviceStatus Status { get; set; } = DeviceStatus.Unknown;
    public double? LastLatencyMs { get; set; }
    public double? LastMinLatencyMs { get; set; }
    public double? LastMaxLatencyMs { get; set; }
    public double? LastJitterMs { get; set; }
    public double LastPacketLossPercent { get; set; }
    public string QualityLabel { get; set; } = "Chưa đo";
    public string? LastMessage { get; set; }
    public string? ResolvedIp { get; set; }
    public DateTime? LastCheckedUtc { get; set; }
    public int ConsecutiveFailures { get; set; }
    public double UptimePercent { get; set; } = 100.0;
}

public class CreateDeviceRequest
{
    public string Name { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public string Group { get; set; } = "General";
    public MonitorProtocol Protocol { get; set; } = MonitorProtocol.ICMP;
    public int? Port { get; set; }
    public string? HttpPath { get; set; }
    public int LatencyWarningMs { get; set; } = 150;
    public int TimeoutMs { get; set; } = 3000;
    public int PingCount { get; set; } = 4;
    public bool Enabled { get; set; } = true;
}

public class QuickProbeRequest
{
    public string Host { get; set; } = string.Empty;
    public MonitorProtocol Protocol { get; set; } = MonitorProtocol.ICMP;
    public int? Port { get; set; }
    public string? HttpPath { get; set; }
    public int TimeoutMs { get; set; } = 3000;
    public int PingCount { get; set; } = 4;
}
