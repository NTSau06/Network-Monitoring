using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface INetworkProbeService
{
    Task<CheckResult> ProbeAsync(Device device, CancellationToken cancellationToken = default);
}
