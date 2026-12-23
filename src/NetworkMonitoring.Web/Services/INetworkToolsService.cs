using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface INetworkToolsService
{
    Task<PortScanResult> ScanPortsAsync(PortScanRequest request, CancellationToken cancellationToken = default);
    Task<DnsSslInspectResult> InspectDnsAndSslAsync(DnsSslInspectRequest request, CancellationToken cancellationToken = default);
    Task<TracerouteResult> TracerouteAsync(TracerouteRequest request, CancellationToken cancellationToken = default);
    Task<GeoIpResult> LookupGeoIpAsync(GeoIpRequest request, CancellationToken cancellationToken = default);
}
