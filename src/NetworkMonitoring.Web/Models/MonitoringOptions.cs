namespace NetworkMonitoring.Web.Models;

public class MonitoringOptions
{
    public const string SectionName = "Monitoring";

    public int CheckIntervalSeconds { get; set; } = 10;
    public int DefaultTimeoutMs { get; set; } = 3000;
    public int MaxHistoryPerDevice { get; set; } = 120;
    public int MaxAlerts { get; set; } = 200;
    public string DataDirectory { get; set; } = "data";
}
