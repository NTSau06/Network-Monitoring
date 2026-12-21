using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class NetworkToolsService : INetworkToolsService
{
    private static readonly Dictionary<int, string> KnownServices = new()
    {
        [21] = "FTP",
        [22] = "SSH",
        [23] = "Telnet",
        [25] = "SMTP",
        [53] = "DNS",
        [80] = "HTTP",
        [110] = "POP3",
        [135] = "MSRPC",
        [139] = "NetBIOS",
        [143] = "IMAP",
        [443] = "HTTPS",
        [445] = "SMB",
        [587] = "SMTP-TLS",
        [993] = "IMAPS",
        [995] = "POP3S",
        [1433] = "SQL Server",
        [3306] = "MySQL",
        [3389] = "RDP",
        [5080] = "NetPulse Web",
        [5432] = "PostgreSQL",
        [6379] = "Redis",
        [8080] = "HTTP-Alt",
        [8443] = "HTTPS-Alt",
        [9000] = "App/Admin",
        [27017] = "MongoDB"
    };

    private static readonly int[] DefaultPorts =
    {
        21, 22, 23, 25, 53, 80, 110, 143, 443, 445,
        1433, 3306, 3389, 5080, 5432, 6379, 8080, 8443
    };

    public async Task<PortScanResult> ScanPortsAsync(PortScanRequest request, CancellationToken cancellationToken = default)
    {
        var swTotal = Stopwatch.StartNew();
        var host = CleanHost(request.Host);
        var timeoutMs = Math.Clamp(request.TimeoutMs <= 0 ? 1200 : request.TimeoutMs, 250, 5000);
        var ports = ParsePorts(request.Ports);

        string? resolvedIp = null;
        try
        {
            if (IPAddress.TryParse(host, out var parsed))
            {
                resolvedIp = parsed.ToString();
            }
            else
            {
                var addrs = await Dns.GetHostAddressesAsync(host, cancellationToken);
                resolvedIp = (addrs.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addrs.FirstOrDefault())?.ToString();
            }
        }
        catch { }

        var target = resolvedIp ?? host;
        var bag = new ConcurrentBag<PortScanItem>();
        using var semaphore = new SemaphoreSlim(20);

        var tasks = ports.Select(async port =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                var item = await ProbePortAsync(target, port, timeoutMs, cancellationToken);
                bag.Add(item);
            }
            finally
            {
                semaphore.Release();
            }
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
        var result = new DnsSslInspectResult
        {
            Host = host,
            CheckedAtUtc = DateTime.UtcNow
        };

        // 1. DNS Resolution
        var swDns = Stopwatch.StartNew();
        try
        {
            var entry = await Dns.GetHostEntryAsync(host, cancellationToken);
            swDns.Stop();
            result.CanonicalName = entry.HostName;
            result.IPv4Addresses = entry.AddressList
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.ToString())
                .Distinct()
                .ToList();
            result.IPv6Addresses = entry.AddressList
                .Where(a => a.AddressFamily == AddressFamily.InterNetworkV6)
                .Select(a => a.ToString())
                .Distinct()
                .ToList();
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

        // 2. SSL / TLS Certificate Inspection
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(4500);

            await client.ConnectAsync(host, port, cts.Token);

            X509Certificate2? capturedCert = null;
            using var ssl = new SslStream(client.GetStream(), false, (_, cert, _, _) =>
            {
                if (cert is not null)
                {
                    capturedCert = new X509Certificate2(cert);
                }
                return true;
            });

            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host
            }, cts.Token);

            if (capturedCert is not null)
            {
                using (capturedCert)
                {
                    var now = DateTime.UtcNow;
                    var notAfterUtc = capturedCert.NotAfter.ToUniversalTime();
                    var daysLeft = (int)Math.Floor((notAfterUtc - now).TotalDays);

                    result.HasSsl = true;
                    result.SslSubject = capturedCert.Subject;
                    result.SslIssuer = capturedCert.Issuer;
                    result.SslNotBeforeUtc = capturedCert.NotBefore.ToUniversalTime();
                    result.SslNotAfterUtc = notAfterUtc;
                    result.SslDaysRemaining = daysLeft;
                    result.SslProtocol = ssl.SslProtocol.ToString();
                    result.SslThumbprint = capturedCert.Thumbprint;
                    result.SslStatus = daysLeft < 0
                        ? "Đã hết hạn"
                        : daysLeft <= 30
                            ? "Sắp hết hạn"
                            : "Hợp lệ";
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

            return new PortScanItem
            {
                Port = port,
                ServiceName = service,
                IsOpen = true,
                LatencyMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2)
            };
        }
        catch
        {
            return new PortScanItem
            {
                Port = port,
                ServiceName = service,
                IsOpen = false,
                LatencyMs = null
            };
        }
    }

    private static List<int> ParsePorts(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultPorts.ToList();
        }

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
                    for (var p = start; p <= end && set.Count < 100; p++)
                    {
                        set.Add(p);
                    }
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
        {
            return uri.Host;
        }
        return trimmed;
    }
}
