using System.Collections.Concurrent;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class NetworkInterfaceService : INetworkInterfaceService
{
    private readonly record struct Snapshot(long BytesRx, long BytesTx, DateTime CapturedAtUtc);
    private readonly ConcurrentDictionary<string, Snapshot> _previous = new();

    public IReadOnlyList<NetworkInterfaceStat> GetInterfaceStats()
    {
        var now = DateTime.UtcNow;
        var results = new List<NetworkInterfaceStat>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                continue;

            try
            {
                var stats = nic.GetIPStatistics();
                var ipProps = nic.GetIPProperties();
                var ipv4 = ipProps.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                    ?.Address.ToString() ?? "-";

                var macBytes = nic.GetPhysicalAddress().GetAddressBytes();
                var mac = macBytes.Length > 0
                    ? string.Join(":", macBytes.Select(b => b.ToString("X2")))
                    : "-";

                double rxKBps = 0;
                double txKBps = 0;

                if (_previous.TryGetValue(nic.Id, out var prev))
                {
                    var elapsedSec = (now - prev.CapturedAtUtc).TotalSeconds;
                    if (elapsedSec > 0.2)
                    {
                        var deltaRx = Math.Max(0, stats.BytesReceived - prev.BytesRx);
                        var deltaTx = Math.Max(0, stats.BytesSent - prev.BytesTx);
                        rxKBps = Math.Round(deltaRx / 1024.0 / elapsedSec, 2);
                        txKBps = Math.Round(deltaTx / 1024.0 / elapsedSec, 2);
                    }
                }

                _previous[nic.Id] = new Snapshot(stats.BytesReceived, stats.BytesSent, now);

                results.Add(new NetworkInterfaceStat
                {
                    Id = nic.Id,
                    Name = nic.Name,
                    Description = nic.Description,
                    InterfaceType = nic.NetworkInterfaceType.ToString(),
                    OperationalStatus = nic.OperationalStatus.ToString(),
                    IpAddress = ipv4,
                    MacAddress = mac,
                    LinkSpeedMbps = nic.Speed > 0 ? nic.Speed / 1_000_000 : 0,
                    TotalBytesReceived = stats.BytesReceived,
                    TotalBytesSent = stats.BytesSent,
                    RxKBps = rxKBps,
                    TxKBps = txKBps,
                    UnicastPacketsReceived = stats.UnicastPacketsReceived,
                    UnicastPacketsSent = stats.UnicastPacketsSent,
                    CapturedAtUtc = now
                });
            }
            catch
            {
                // Skip interfaces whose counters are unavailable on the host OS
            }
        }

        return results
            .OrderByDescending(i => i.OperationalStatus == "Up")
            .ThenByDescending(i => i.RxKBps + i.TxKBps)
            .ThenBy(i => i.Name)
            .ToList();
    }
}
