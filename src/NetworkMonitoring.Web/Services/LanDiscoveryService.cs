using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class LanDiscoveryService : ILanDiscoveryService
{
    private readonly IDataStore _store;
    private readonly ILogger<LanDiscoveryService> _logger;
    private LanScanResult? _lastResult;

    public LanDiscoveryService(IDataStore store, ILogger<LanDiscoveryService> logger)
    {
        _store = store;
        _logger = logger;
    }

    public LanScanResult? GetLastScanResult() => _lastResult;

    public async Task<LanScanResult> ScanSubnetAsync(string? subnetPrefix = null, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var (detectedPrefix, localIp, localMac, gatewayIp) = DetectActiveLanInfo();
        var prefix = NormalizePrefix(subnetPrefix) ?? detectedPrefix ?? "192.168.1";

        var monitoredHosts = _store.GetDevices()
            .SelectMany(d => new[] { d.Host, d.ResolvedIp ?? string.Empty })
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var discovered = new ConcurrentBag<LanDiscoveredDevice>();
        using var semaphore = new SemaphoreSlim(48);

        var tasks = Enumerable.Range(1, 254).Select(async lastOctet =>
        {
            var ip = $"{prefix}.{lastOctet}";
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                var found = await ProbeLanHostAsync(ip, ip == localIp, ip == gatewayIp, monitoredHosts.Contains(ip), cancellationToken);
                if (found is not null)
                {
                    discovered.Add(found);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Ignore unreachable host errors
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);

        // Read OS ARP table AFTER ping sweep so freshly discovered hosts have ARP entries populated
        var arpTable = await ReadArpTableAsync(cancellationToken);
        if (!string.IsNullOrWhiteSpace(localIp) && !string.IsNullOrWhiteSpace(localMac))
        {
            arpTable[localIp] = localMac;
        }

        // Also include dynamic ARP entries in this subnet that might block ICMP echo (e.g. phones/Windows firewall)
        var foundIps = discovered.Select(d => d.IpAddress).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in arpTable)
        {
            if (kv.Key.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase)
                && !kv.Key.EndsWith(".255", StringComparison.OrdinalIgnoreCase)
                && !foundIps.Contains(kv.Key))
            {
                var hostName = await ResolveHostnameShortAsync(kv.Key, cancellationToken);
                discovered.Add(new LanDiscoveredDevice
                {
                    IpAddress = kv.Key,
                    MacAddress = kv.Value,
                    Hostname = hostName,
                    LatencyMs = 0,
                    JitterMs = 0,
                    PacketLossPercent = 0,
                    QualityLabel = "ARP Active (Firewall ICMP)",
                    IsGateway = kv.Key == gatewayIp,
                    IsLocalHost = kv.Key == localIp,
                    AlreadyMonitored = monitoredHosts.Contains(kv.Key),
                    DiscoveredAtUtc = DateTime.UtcNow
                });
            }
        }

        var list = discovered.ToList();
        foreach (var item in list)
        {
            if (arpTable.TryGetValue(item.IpAddress, out var mac))
            {
                item.MacAddress = mac;
            }
            if (item.IsLocalHost && (string.IsNullOrWhiteSpace(item.Hostname) || item.Hostname == "-"))
            {
                item.Hostname = Environment.MachineName;
            }
        }

        list = list
            .OrderByDescending(d => d.IsGateway)
            .ThenByDescending(d => d.IsLocalHost)
            .ThenBy(d => ParseLastOctet(d.IpAddress))
            .ToList();

        sw.Stop();

        var scanResult = new LanScanResult
        {
            SubnetPrefix = $"{prefix}.0/24",
            LocalIp = localIp ?? "-",
            GatewayIp = gatewayIp,
            ScannedHostsCount = 254,
            OnlineHostsCount = list.Count,
            DurationSeconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
            CompletedAtUtc = DateTime.UtcNow,
            Devices = list
        };

        _lastResult = scanResult;
        _logger.LogInformation("LAN scan completed on {Subnet}: {Count} hosts found in {Duration}s",
            scanResult.SubnetPrefix, scanResult.OnlineHostsCount, scanResult.DurationSeconds);

        return scanResult;
    }

    private static async Task<LanDiscoveredDevice?> ProbeLanHostAsync(
        string ip,
        bool isLocalHost,
        bool isGateway,
        bool alreadyMonitored,
        CancellationToken ct)
    {
        using var ping = new Ping();
        var swFirst = Stopwatch.StartNew();
        var first = await ping.SendPingAsync(ip, 450);
        swFirst.Stop();

        if (first.Status != IPStatus.Success)
        {
            return null;
        }

        // Device responded! Send 2 more quick pings to estimate jitter & packet loss accurately
        var rtts = new List<double>(3)
        {
            first.RoundtripTime > 0 ? first.RoundtripTime : Math.Round(swFirst.Elapsed.TotalMilliseconds, 2)
        };

        for (var i = 0; i < 2; i++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var sw = Stopwatch.StartNew();
                var reply = await ping.SendPingAsync(ip, 600);
                sw.Stop();
                if (reply.Status == IPStatus.Success)
                {
                    rtts.Add(reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(sw.Elapsed.TotalMilliseconds, 2));
                }
            }
            catch
            {
                // Count as packet lost
            }
        }

        var avg = Math.Round(rtts.Average(), 2);
        var jitter = NetworkProbeService.CalculateJitter(rtts);
        var loss = Math.Round((double)(3 - rtts.Count) / 3 * 100.0, 1);
        var hostname = await ResolveHostnameShortAsync(ip, ct);

        return new LanDiscoveredDevice
        {
            IpAddress = ip,
            Hostname = hostname,
            LatencyMs = avg,
            JitterMs = jitter,
            PacketLossPercent = loss,
            QualityLabel = NetworkProbeService.EvaluateQuality(avg, jitter, loss),
            IsGateway = isGateway,
            IsLocalHost = isLocalHost,
            AlreadyMonitored = alreadyMonitored,
            DiscoveredAtUtc = DateTime.UtcNow
        };
    }

    private static async Task<string> ResolveHostnameShortAsync(string ip, CancellationToken ct)
    {
        try
        {
            var dnsTask = Dns.GetHostEntryAsync(ip);
            var completed = await Task.WhenAny(dnsTask, Task.Delay(350, ct));
            if (completed == dnsTask && dnsTask.Status == TaskStatus.RanToCompletion)
            {
                var name = dnsTask.Result.HostName;
                if (!string.IsNullOrWhiteSpace(name) && !name.Equals(ip, StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }
        }
        catch
        {
            // Reverse DNS not available for every device on consumer LANs
        }
        return "-";
    }

    private static async Task<Dictionary<string, string>> ReadArpTableAsync(CancellationToken ct)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "arp",
                    Arguments = "-a",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };
            proc.Start();
            var output = await proc.StandardOutput.ReadToEndAsync(ct);
            await proc.WaitForExitAsync(ct);

            // Matches Windows ("192.168.1.1   aa-bb-cc-dd-ee-ff   dynamic") and Linux ("(192.168.1.1) at aa:bb:cc:dd:ee:ff")
            var rx = new Regex(@"(\d{1,3}(?:\.\d{1,3}){3})[^\r\n]*?([0-9a-fA-F]{2}(?:[:-][0-9a-fA-F]{2}){5})", RegexOptions.Compiled);
            foreach (Match m in rx.Matches(output))
            {
                var ip = m.Groups[1].Value;
                var mac = m.Groups[2].Value.Replace('-', ':').ToUpperInvariant();
                if (mac is "FF:FF:FF:FF:FF:FF" or "00:00:00:00:00:00") continue;
                if (ip.StartsWith("224.") || ip.StartsWith("239.") || ip.StartsWith("255.")) continue;
                map[ip] = mac;
            }
        }
        catch
        {
            // ARP command unavailable
        }
        return map;
    }

    private static (string? Prefix, string? LocalIp, string? LocalMac, string? GatewayIp) DetectActiveLanInfo()
    {
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var ipProps = nic.GetIPProperties();
                var gw = ipProps.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (gw is null) continue;

                var ipv4 = ipProps.UnicastAddresses
                    .Select(u => u.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                if (ipv4 is null) continue;

                var ipStr = ipv4.ToString();
                var parts = ipStr.Split('.');
                if (parts.Length != 4) continue;

                var macBytes = nic.GetPhysicalAddress().GetAddressBytes();
                var mac = macBytes.Length > 0
                    ? string.Join(":", macBytes.Select(b => b.ToString("X2")))
                    : null;

                return ($"{parts[0]}.{parts[1]}.{parts[2]}", ipStr, mac, gw.ToString());
            }
        }
        catch
        {
            // Ignore interface enumeration failures
        }
        return (null, null, null, null);
    }

    private static string? NormalizePrefix(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var clean = input.Trim().Split('/')[0];
        var parts = clean.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is 3 or 4 && parts.Take(3).All(p => byte.TryParse(p, out _)))
        {
            return $"{parts[0]}.{parts[1]}.{parts[2]}";
        }
        return null;
    }

    private static int ParseLastOctet(string ip)
    {
        var parts = ip.Split('.');
        return parts.Length == 4 && int.TryParse(parts[3], out var n) ? n : 999;
    }
}
