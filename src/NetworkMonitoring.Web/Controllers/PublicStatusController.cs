using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/public")]
[AllowAnonymous]
public class PublicStatusController : ControllerBase
{
    private readonly IDataStore _store;

    public PublicStatusController(IDataStore store)
    {
        _store = store;
    }

    [HttpGet("status")]
    public ActionResult<PublicStatusSummary> GetPublicStatus()
    {
        var devices = _store.GetDevices().Where(d => d.Enabled).ToList();
        var services = devices.Select(d =>
        {
            var hist = _store.GetDeviceHistory(d.Id, 30);
            return new PublicServiceStatus
            {
                Id = d.Id,
                Name = d.Name,
                Group = d.Group,
                Protocol = d.Protocol.ToString(),
                Status = d.Status.ToString(),
                LastLatencyMs = d.LastLatencyMs,
                UptimePercent = d.UptimePercent,
                QualityLabel = d.QualityLabel,
                LastCheckedUtc = d.LastCheckedUtc,
                HistoryBars = hist.Select(h => new PublicServiceBar
                {
                    TimestampUtc = h.TimestampUtc,
                    Status = h.Status.ToString(),
                    LatencyMs = h.LatencyMs
                }).ToList()
            };
        }).ToList();

        var online = devices.Count(d => d.Status == DeviceStatus.Online);
        var degraded = devices.Count(d => d.Status == DeviceStatus.Warning);
        var outage = devices.Count(d => d.Status == DeviceStatus.Offline);

        var (overallStatus, overallMsg) = outage > 0
            ? ("Outage", $"Phát hiện {outage} dịch vụ đang gián đoạn kết nối")
            : degraded > 0
                ? ("Degraded", $"Có {degraded} dịch vụ đang phản hồi chậm / cảnh báo")
                : ("Operational", "Tất cả hệ thống đang hoạt động bình thường");

        var avgUptime = devices.Count > 0 ? Math.Round(devices.Average(d => d.UptimePercent), 2) : 100.0;
        var incidents = _store.GetAlerts(unacknowledgedOnly: false, limit: 15)
            .Select(a => new AlertEvent
            {
                Id = a.Id,
                DeviceId = a.DeviceId,
                DeviceName = a.DeviceName,
                Host = "-",
                Severity = a.Severity,
                Title = a.Title,
                Message = a.Message,
                CreatedAtUtc = a.CreatedAtUtc,
                Acknowledged = a.Acknowledged
            }).ToList();

        return Ok(new PublicStatusSummary
        {
            OverallStatus = overallStatus,
            OverallMessage = overallMsg,
            OverallUptimePercent = avgUptime,
            TotalServices = devices.Count,
            OnlineServices = online,
            DegradedServices = degraded,
            OutageServices = outage,
            ServerTimeUtc = DateTime.UtcNow,
            Services = services,
            RecentIncidents = incidents
        });
    }
}
