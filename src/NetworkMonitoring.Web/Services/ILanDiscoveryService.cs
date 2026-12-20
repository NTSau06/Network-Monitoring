using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface ILanDiscoveryService
{
    Task<LanScanResult> ScanSubnetAsync(string? subnetPrefix = null, CancellationToken cancellationToken = default);
    LanScanResult? GetLastScanResult();
}
