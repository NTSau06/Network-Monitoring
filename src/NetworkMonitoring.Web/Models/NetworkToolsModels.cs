namespace NetworkMonitoring.Web.Models;

public class PortScanRequest
{
    public string Host { get; set; } = string.Empty;
    public string? Ports { get; set; } // Optional comma-separated ports or range e.g. "22,80,443,8000-8010"
    public int TimeoutMs { get; set; } = 1200;
}

public class PortScanItem
{
    public int Port { get; set; }
    public string ServiceName { get; set; } = "Unknown";
    public bool IsOpen { get; set; }
    public double? LatencyMs { get; set; }
}

public class PortScanResult
{
    public string Host { get; set; } = string.Empty;
    public string? ResolvedIp { get; set; }
    public int TotalScanned { get; set; }
    public int OpenCount { get; set; }
    public double DurationSeconds { get; set; }
    public DateTime CompletedAtUtc { get; set; } = DateTime.UtcNow;
    public List<PortScanItem> Ports { get; set; } = new();
}

public class DnsSslInspectRequest
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 443;
}

public class DnsSslInspectResult
{
    public string Host { get; set; } = string.Empty;
    public List<string> IPv4Addresses { get; set; } = new();
    public List<string> IPv6Addresses { get; set; } = new();
    public string? CanonicalName { get; set; }
    public double DnsLookupMs { get; set; }

    public bool HasSsl { get; set; }
    public string? SslSubject { get; set; }
    public string? SslIssuer { get; set; }
    public DateTime? SslNotBeforeUtc { get; set; }
    public DateTime? SslNotAfterUtc { get; set; }
    public int? SslDaysRemaining { get; set; }
    public string? SslProtocol { get; set; }
    public string? SslThumbprint { get; set; }
    public string? SslStatus { get; set; }
    public string? SslError { get; set; }
    public DateTime CheckedAtUtc { get; set; } = DateTime.UtcNow;
}

public class RuntimeSettings
{
    public int CheckIntervalSeconds { get; set; } = 10;
    public int DefaultTimeoutMs { get; set; } = 3000;
    public bool WebhookEnabled { get; set; }
    public string WebhookUrl { get; set; } = string.Empty;
    public bool TelegramEnabled { get; set; }
    public string TelegramBotToken { get; set; } = string.Empty;
    public string TelegramChatId { get; set; } = string.Empty;
    public bool NotifyOnWarning { get; set; } = true;
    public bool NotifyOnRecovery { get; set; } = true;
}
