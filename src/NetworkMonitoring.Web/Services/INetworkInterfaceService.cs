using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface INetworkInterfaceService
{
    IReadOnlyList<NetworkInterfaceStat> GetInterfaceStats();
}
