using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class NetworkToolsService : INetworkToolsService
{
    private readonly IHttpClientFactory _httpClientFactory;

    private static readonly Dictionary<int, string> KnownServices = new()
    {
        [21] = "FTP", [22] = "SSH", [23] = "Telnet", [25] = "SMTP",
        [53] = "DNS", [80] = "HTTP", [110] = "POP3", [135] = "MSRPC",
        [139] = "NetBIOS", [143] = "IMAP", [443] = "HTTPS", [445] = "SMB",
        [587] = "SMTP-TLS", [993] = "IMAPS", [995] = "POP3S", [1433] = "SQL Server",
        [3306] = "MySQL", [3389] = "RDP", [5080] = "NetPulse Web", [5432] = "PostgreSQL",
        [6379] = "Redis", [8080] = "HTTP-Alt", [8443] = "HTTPS-Alt", [9000] = "App/Admin",
        [27017] = "MongoDB"
    };

    private static readonly int[] DefaultPorts =
    {
        21, 22, 23, 25, 53, 80, 110, 143, 443, 445,
        1433, 3306, 3389, 5080, 5432, 6379, 8080, 8443
    };

    public NetworkToolsService(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<PortScanResult> ScanPortsAsync(PortScanRequest request, CancellationToken cancellationToken = default)
    {
        var swTotal = Stopwatch.StartNew();
        var host = CleanHost(request.Host);
        var timeoutMs = Math.Clamp(request.TimeoutMs <= 0 ? 1200 : request.TimeoutMs, 250, 5000);
        var ports = ParsePorts(request.Ports);
        var resolvedIp = await ResolveIpv4Async(host, cancellationToken);

        var target = resolvedIp ?? host;
        var bag = new ConcurrentBag<PortScanItem>();
        using var semaphore = new SemaphoreSlim(20);

        var tasks = ports.Select(async port =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try { bag.Add(await ProbePortAsync(target, port, timeoutMs, cancellationToken)); }
            finally { semaphore.Release(); }
        });

        await Task.WhenAll(tasks);
        swTotal.Stop();

        var ordered = bag.OrderByDescending(p => p.IsOpen).ThenBy(p => p.Port).ToList();
        return new PortScanResult
        {
            Host = host,
            ResolvedIp = resolvedIp,
            TotalScanned = ordered.Count,
            OpenCount = ordered.Count(p => p.IsOpen),
            DurationSeconds = Math.Round(swTotal.Elapsed.TotalSeconds, 2),
            CompletedAtUtc = DateTime.UtcNow,
            Ports = ordered
        };
    }

    public async Task<DnsSslInspectResult> InspectDnsAndSslAsync(DnsSslInspectRequest request, CancellationToken cancellationToken = default)
    {
        var host = CleanHost(request.Host);
        var port = request.Port is >= 1 and <= 65535 ? request.Port : 443;
        var result = new DnsSslInspectResult { Host = host, CheckedAtUtc = DateTime.UtcNow };

        var swDns = Stopwatch.StartNew();
        try
        {
            var entry = await Dns.GetHostEntryAsync(host, cancellationToken);
            swDns.Stop();
            result.CanonicalName = entry.HostName;
            result.IPv4Addresses = entry.AddressList.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).Distinct().ToList();
            result.IPv6Addresses = entry.AddressList.Where(a => a.AddressFamily == AddressFamily.InterNetworkV6).Select(a => a.ToString()).Distinct().ToList();
        }
        catch
        {
            swDns.Stop();
            if (IPAddress.TryParse(host, out var ip))
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork) result.IPv4Addresses.Add(ip.ToString());
                else result.IPv6Addresses.Add(ip.ToString());
            }
        }
        result.DnsLookupMs = Math.Round(swDns.Elapsed.TotalMilliseconds, 2);

        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(4500);
            await client.ConnectAsync(host, port, cts.Token);

            X509Certificate2? capturedCert = null;
            using var ssl = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
            {
                if (cert is not null) capturedCert = new X509Certificate2(cert);
                return true;
            });

            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cts.Token);

            if (capturedCert is not null)
            {
                using (capturedCert)
                {
                    var notAfterUtc = capturedCert.NotAfter.ToUniversalTime();
                    var daysLeft = (int)Math.Floor((notAfterUtc - DateTime.UtcNow).TotalDays);
                    result.HasSsl = true;
                    result.SslSubject = capturedCert.Subject;
                    result.SslIssuer = capturedCert.Issuer;
                    result.SslNotBeforeUtc = capturedCert.NotBefore.ToUniversalTime();
                    result.SslNotAfterUtc = notAfterUtc;
                    result.SslDaysRemaining = daysLeft;
                    result.SslProtocol = ssl.SslProtocol.ToString();
                    result.SslThumbprint = capturedCert.Thumbprint;
                    result.SslStatus = daysLeft < 0 ? "Đã hết hạn" : daysLeft <= 30 ? "Sắp hết hạn" : "Hợp lệ";
                }
            }
        }
        catch (Exception ex)
        {
            result.HasSsl = false;
            result.SslStatus = "Không có SSL/TLS";
            result.SslError = ex.GetBaseException().Message;
        }

        return result;
    }

    public async Task<TracerouteResult> TracerouteAsync(TracerouteRequest request, CancellationToken cancellationToken = default)
    {
        var swTotal = Stopwatch.StartNew();
        var host = CleanHost(request.Host);
        var maxHops = Math.Clamp(request.MaxHops <= 0 ? 16 : request.MaxHops, 1, 30);
        var timeoutMs = Math.Clamp(request.TimeoutMs <= 0 ? 1000 : request.TimeoutMs, 300, 3000);
        var resolvedIp = await ResolveIpv4Async(host, cancellationToken);

        var result = new TracerouteResult
        {
            Host = host,
            ResolvedIp = resolvedIp
        };

        if (string.IsNullOrWhiteSpace(resolvedIp))
        {
            swTotal.Stop();
            result.DurationSeconds = Math.Round(swTotal.Elapsed.TotalSeconds, 2);
            result.Note = "Không thể phân giải tên miền sang địa chỉ IP.";
            return result;
        }

        var buffer = new byte[32];
        var consecutiveTimeouts = 0;

        try
        {
            using var ping = new Ping();
            for (var ttl = 1; ttl <= maxHops; ttl++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var options = new PingOptions(ttl, dontFragment: true);
                var swHop = Stopwatch.StartNew();
                var reply = await ping.SendPingAsync(resolvedIp, timeoutMs, buffer, options);
                swHop.Stop();

                if (reply.Status is IPStatus.Success or IPStatus.TtlExpired or IPStatus.TimeExceeded)
                {
                    consecutiveTimeouts = 0;
                    var hopIp = reply.Address?.ToString() ?? "*";
                    var rtt = reply.RoundtripTime > 0 ? reply.RoundtripTime : Math.Round(swHop.Elapsed.TotalMilliseconds, 2);
                    var hopHost = hopIp != "*" ? await ResolveHostnameShortAsync(hopIp, cancellationToken) : "-";

                    result.Hops.Add(new TracerouteHop
                    {
                        Hop = ttl,
                        IpAddress = hopIp,
                        Hostname = hopHost,
                        LatencyMs = rtt,
                        Status = reply.Status == IPStatus.Success ? "Destination" : "Hop"
                    });

                    if (reply.Status == IPStatus.Success || hopIp == resolvedIp)
                    {
                        result.Completed = true;
                        break;
                    }
                }
                else
                {
                    consecutiveTimeouts++;
                    result.Hops.Add(new TracerouteHop
                    {
                        Hop = ttl,
                        IpAddress = "*",
                        Hostname = "-",
                        LatencyMs = null,
                        Status = reply.Status.ToString()
                    });

                    // Detect cloud container blocking ICMP raw sockets early
                    if (ttl >= 4 && result.Hops.All(h => h.IpAddress == "*") &&
                        string.Equals(Environment.GetEnvironmentVariable("CLOUD_MODE"), "true", StringComparison.OrdinalIgnoreCase))
                    {
                        result.IcmpRestricted = true;
                        result.Note = "Môi trường Container Cloud chặn gói ICMP Traceroute (raw socket). Đã đo kết nối TCP trực tiếp tới đích để thay thế.";
                        var tcpItem = await ProbePortAsync(resolvedIp, 443, 1800, cancellationToken);
                        if (!tcpItem.IsOpen) tcpItem = await ProbePortAsync(resolvedIp, 80, 1800, cancellationToken);
                        if (tcpItem.IsOpen)
                        {
                            result.Hops.Add(new TracerouteHop
                            {
                                Hop = ttl + 1,
                                IpAddress = resolvedIp,
                                Hostname = host,
                                LatencyMs = tcpItem.LatencyMs,
                                Status = $"TCP:{tcpItem.Port} Reachable"
                            });
                            result.Completed = true;
                        }
                        break;
                    }

                    if (consecutiveTimeouts >= 5) break;
                }
            }
        }
        catch (Exception ex)
        {
            result.IcmpRestricted = true;
            result.Note = $"Hệ thống hạn chế ICMP Traceroute ({ex.GetBaseException().Message}).";
        }

        swTotal.Stop();
        result.DurationSeconds = Math.Round(swTotal.Elapsed.TotalSeconds, 2);
        return result;
    }

    public async Task<GeoIpResult> LookupGeoIpAsync(GeoIpRequest request, CancellationToken cancellationToken = default)
    {
        var host = CleanHost(request.Host);
        var ip = await ResolveIpv4Async(host, cancellationToken);

        var result = new GeoIpResult
        {
            Host = host,
            IpAddress = ip ?? "-"
        };

        if (string.IsNullOrWhiteSpace(ip))
        {
            result.Success = false;
            result.Error = "Không thể phân giải địa chỉ IP của mục tiêu.";
            return result;
        }

        if (IsPrivateOrLoopback(ip))
        {
            result.Success = true;
            result.Country = "Mạng Nội bộ (LAN / Loopback)";
            result.CountryCode = "LAN";
            result.City = "Private Subnet";
            result.Isp = "Local Area Network";
            result.Org = "RFC 1918 / Localhost";
            result.Asn = "Private IP";
            return result;
        }

        try
        {
            var client = _httpClientFactory.CreateClient("NetworkProbe");
            client.Timeout = TimeSpan.FromSeconds(5);
            var url = $"http://ip-api.com/json/{Uri.EscapeDataString(ip)}?fields=status,message,country,countryCode,regionName,city,isp,org,as,lat,lon,timezone,query";
            using var res = await client.GetAsync(url, cancellationToken);
            var json = await res.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("status", out var st) && st.GetString() == "success")
            {
                result.Success = true;
                result.IpAddress = GetStr(root, "query") ?? ip;
                result.Country = GetStr(root, "country") ?? "-";
                result.CountryCode = GetStr(root, "countryCode") ?? "-";
                result.Region = GetStr(root, "regionName") ?? "-";
                result.City = GetStr(root, "city") ?? "-";
                result.Isp = GetStr(root, "isp") ?? "-";
                result.Org = GetStr(root, "org") ?? "-";
                result.Asn = GetStr(root, "as") ?? "-";
                result.Timezone = GetStr(root, "timezone") ?? "-";
                if (root.TryGetProperty("lat", out var lat) && lat.TryGetDouble(out var latV)) result.Latitude = latV;
                if (root.TryGetProperty("lon", out var lon) && lon.TryGetDouble(out var lonV)) result.Longitude = lonV;
            }
            else
            {
                result.Success = false;
                result.Error = GetStr(root, "message") ?? "Không tra cứu được thông tin GeoIP.";
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Error = $"Lỗi tra cứu GeoIP: {ex.GetBaseException().Message}";
        }

        return result;
    }

    private static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool IsPrivateOrLoopback(string ipStr)
    {
        if (!IPAddress.TryParse(ipStr, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (b.Length != 4) return false;
        return b[0] == 10
            || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }

    private static async Task<string?> ResolveIpv4Async(string host, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var parsed)) return parsed.ToString();
        try
        {
            var addrs = await Dns.GetHostAddressesAsync(host, ct);
            return (addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault())?.ToString();
        }
        catch { return null; }
    }

    private static async Task<string> ResolveHostnameShortAsync(string ip, CancellationToken ct)
    {
        try
        {
            var task = Dns.GetHostEntryAsync(ip);
            var done = await Task.WhenAny(task, Task.Delay(300, ct));
            if (done == task && task.Status == TaskStatus.RanToCompletion && !string.IsNullOrWhiteSpace(task.Result.HostName))
            {
                return task.Result.HostName;
            }
        }
        catch { }
        return "-";
    }

    private static async Task<PortScanItem> ProbePortAsync(string host, int port, int timeoutMs, CancellationToken ct)
    {
        var service = KnownServices.TryGetValue(port, out var name) ? name : "Custom";
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(host, port, cts.Token);
            sw.Stop();

            return new PortScanItem { Port = port, ServiceName = service, IsOpen = true, LatencyMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2) };
        }
        catch
        {
            return new PortScanItem { Port = port, ServiceName = service, IsOpen = false, LatencyMs = null };
        }
    }

    private static List<int> ParsePorts(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return DefaultPorts.ToList();

        var set = new SortedSet<int>();
        foreach (var token in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token.Contains('-'))
            {
                var bounds = token.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (bounds.Length == 2 && int.TryParse(bounds[0], out var start) && int.TryParse(bounds[1], out var end))
                {
                    start = Math.Clamp(start, 1, 65535);
                    end = Math.Clamp(end, 1, 65535);
                    if (end < start) (start, end) = (end, start);
                    for (var p = start; p <= end && set.Count < 100; p++) set.Add(p);
                }
            }
            else if (int.TryParse(token, out var single) && single is >= 1 and <= 65535 && set.Count < 100)
            {
                set.Add(single);
            }
        }

        return set.Count > 0 ? set.ToList() : DefaultPorts.ToList();
    }

    private static string CleanHost(string raw)
    {
        var trimmed = raw.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            return uri.Host;
        return trimmed;
    }
}
