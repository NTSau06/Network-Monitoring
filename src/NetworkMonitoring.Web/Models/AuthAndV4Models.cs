namespace NetworkMonitoring.Web.Models;

public class LoginRequest
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class AuthUserInfo
{
    public bool Authenticated { get; set; }
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
}

public class AuditLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string Username { get; set; } = "system";
    public string Role { get; set; } = "System";
    public string Action { get; set; } = string.Empty;
    public string Target { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
}

public class TracerouteRequest
{
    public string Host { get; set; } = string.Empty;
    public int MaxHops { get; set; } = 16;
    public int TimeoutMs { get; set; } = 1000;
}

public class TracerouteHop
{
    public int Hop { get; set; }
    public string IpAddress { get; set; } = "*";
    public string Hostname { get; set; } = "-";
    public double? LatencyMs { get; set; }
    public string Status { get; set; } = "TimedOut";
}

public class TracerouteResult
{
    public string Host { get; set; } = string.Empty;
    public string? ResolvedIp { get; set; }
    public bool Completed { get; set; }
    public bool IcmpRestricted { get; set; }
    public string? Note { get; set; }
    public double DurationSeconds { get; set; }
    public List<TracerouteHop> Hops { get; set; } = new();
}

public class GeoIpRequest
{
    public string Host { get; set; } = string.Empty;
}

public class GeoIpResult
{
    public string Host { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
    public bool Success { get; set; }
    public string? Error { get; set; }
    public string Country { get; set; } = "-";
    public string CountryCode { get; set; } = "-";
    public string Region { get; set; } = "-";
    public string City { get; set; } = "-";
    public string Isp { get; set; } = "-";
    public string Org { get; set; } = "-";
    public string Asn { get; set; } = "-";
    public string Timezone { get; set; } = "-";
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
}

public class PublicServiceBar
{
    public DateTime TimestampUtc { get; set; }
    public string Status { get; set; } = "Unknown";
    public double? LatencyMs { get; set; }
}

public class PublicServiceStatus
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string Protocol { get; set; } = string.Empty;
    public string Status { get; set; } = "Unknown";
    public double? LastLatencyMs { get; set; }
    public double UptimePercent { get; set; }
    public string QualityLabel { get; set; } = "-";
    public DateTime? LastCheckedUtc { get; set; }
    public List<PublicServiceBar> HistoryBars { get; set; } = new();
}

public class PublicStatusSummary
{
    public string OverallStatus { get; set; } = "Operational";
    public string OverallMessage { get; set; } = "Tất cả hệ thống đang hoạt động bình thường";
    public double OverallUptimePercent { get; set; } = 100.0;
    public int TotalServices { get; set; }
    public int OnlineServices { get; set; }
    public int DegradedServices { get; set; }
    public int OutageServices { get; set; }
    public DateTime ServerTimeUtc { get; set; } = DateTime.UtcNow;
    public List<PublicServiceStatus> Services { get; set; } = new();
    public List<AlertEvent> RecentIncidents { get; set; } = new();
}
