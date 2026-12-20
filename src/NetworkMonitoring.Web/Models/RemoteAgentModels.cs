namespace NetworkMonitoring.Web.Models;

public class AgentNicSample
{
    public string Name { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
    public double RxKBps { get; set; }
    public double TxKBps { get; set; }
    public long TotalBytesReceived { get; set; }
    public long TotalBytesSent { get; set; }
}

public class RemoteAgentHeartbeat
{
    public string AgentId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
    public string OsDescription { get; set; } = string.Empty;
    public double CpuUsagePercent { get; set; }
    public double MemoryUsedMb { get; set; }
    public double MemoryTotalMb { get; set; }
    public double MemoryUsagePercent { get; set; }
    public double TotalRxKBps { get; set; }
    public double TotalTxKBps { get; set; }
    public long UptimeSeconds { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public List<AgentNicSample> Interfaces { get; set; } = new();
}

public class RemoteAgentSample
{
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public double CpuUsagePercent { get; set; }
    public double MemoryUsagePercent { get; set; }
    public double TotalRxKBps { get; set; }
    public double TotalTxKBps { get; set; }
}

public class RemoteAgentNode
{
    public string AgentId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
    public string OsDescription { get; set; } = string.Empty;
    public bool IsOnline { get; set; }
    public double CpuUsagePercent { get; set; }
    public double MemoryUsedMb { get; set; }
    public double MemoryTotalMb { get; set; }
    public double MemoryUsagePercent { get; set; }
    public double TotalRxKBps { get; set; }
    public double TotalTxKBps { get; set; }
    public long UptimeSeconds { get; set; }
    public DateTime LastSeenUtc { get; set; } = DateTime.UtcNow;
    public List<AgentNicSample> Interfaces { get; set; } = new();
}
