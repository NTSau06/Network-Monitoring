namespace NetworkMonitoring.Web.Models;

public class CheckResult
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string DeviceId { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public DeviceStatus Status { get; set; } = DeviceStatus.Unknown;
    public double? LatencyMs { get; set; }
    public double? MinLatencyMs { get; set; }
    public double? MaxLatencyMs { get; set; }
    public double? JitterMs { get; set; }
    public double PacketLossPercent { get; set; }
    public int PacketsSent { get; set; } = 1;
    public int PacketsReceived { get; set; }
    public string QualityLabel { get; set; } = "Chưa đo";
    public int? HttpStatusCode { get; set; }
    public string? ResolvedIp { get; set; }
    public string Message { get; set; } = string.Empty;
}
