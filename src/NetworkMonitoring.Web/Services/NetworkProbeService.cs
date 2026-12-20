using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class NetworkProbeService : INetworkProbeService
{
    private readonly IHttpClientFactory _httpClientFactory;

    public NetworkProbeService(IHttpClientFactory httpClientFactory)
    {
        _httpClientFactory = httpClientFactory;
    }

    public async Task<CheckResult> ProbeAsync(Device device, CancellationToken cancellationToken = default)
    {
        return device.Protocol switch
        {
            MonitorProtocol.ICMP => await ProbeIcmpAsync(device, cancellationToken),
            MonitorProtocol.TCP => await ProbeTcpAsync(device, cancellationToken),
            MonitorProtocol.HTTP => await ProbeHttpAsync(device, cancellationToken),
            _ => new CheckResult
            {
                DeviceId = device.Id,
                Status = DeviceStatus.Offline,
                QualityLabel = "Mất kết nối",
                Message = $"Unsupported protocol: {device.Protocol}"
            }
        };
    }

    private async Task<CheckResult> ProbeIcmpAsync(Device device, CancellationToken cancellationToken)
    {
        var count = Math.Clamp(device.PingCount <= 0 ? 4 : device.PingCount, 1, 10);
        var result = new CheckResult
        {
            DeviceId = device.Id,
            TimestampUtc = DateTime.UtcNow,
            PacketsSent = count
        };

        try
        {
            var cleanHost = ExtractHostName(device.Host);
            result.ResolvedIp = await ResolveIpSafeAsync(cleanHost, cancellationToken);

            var rtts = new List<double>(count);
            IPStatus lastFailStatus = IPStatus.Unknown;

            using var ping = new Ping();
            for (var i = 0; i < count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var sw = Stopwatch.StartNew();
                    var reply = await ping.SendPingAsync(cleanHost, device.TimeoutMs);
                    sw.Stop();

                    if (reply.Status == IPStatus.Success)
                    {
                        var rtt = reply.RoundtripTime > 0
                            ? reply.RoundtripTime
                            : Math.Round(sw.Elapsed.TotalMilliseconds, 2);
                        rtts.Add(rtt);
                        result.ResolvedIp ??= reply.Address?.ToString();
                    }
                    else
                    {
                        lastFailStatus = reply.Status;
                    }
                }
                catch
                {
                    lastFailStatus = IPStatus.TimedOut;
                }

                if (i < count - 1)
                {
                    await Task.Delay(50, cancellationToken);
                }
            }

            result.PacketsReceived = rtts.Count;
            result.PacketLossPercent = Math.Round((double)(count - rtts.Count) / count * 100.0, 1);

            if (rtts.Count > 0)
            {
                var avg = Math.Round(rtts.Average(), 2);
                var min = Math.Round(rtts.Min(), 2);
                var max = Math.Round(rtts.Max(), 2);
                var jitter = CalculateJitter(rtts);

                result.LatencyMs = avg;
                result.MinLatencyMs = min;
                result.MaxLatencyMs = max;
                result.JitterMs = jitter;
                result.QualityLabel = EvaluateQuality(avg, jitter, result.PacketLossPercent);

                var isDegraded = avg > device.LatencyWarningMs || result.PacketLossPercent > 0 || jitter > 30;
                result.Status = isDegraded ? DeviceStatus.Warning : DeviceStatus.Online;
                result.Message = $"ICMP {rtts.Count}/{count} gói | Avg {avg:0.##} ms (Min {min:0.##} / Max {max:0.##}) | Jitter {jitter:0.##} ms | Loss {result.PacketLossPercent:0.#}%";
            }
            else
            {
                result.Status = DeviceStatus.Offline;
                result.PacketLossPercent = 100;
                result.QualityLabel = "Mất kết nối";
                result.Message = $"ICMP Failed ({count}/{count} gói mất): {lastFailStatus}";
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            result.Status = DeviceStatus.Offline;
            result.PacketLossPercent = 100;
            result.QualityLabel = "Mất kết nối";
            result.Message = $"ICMP Error: {ex.GetBaseException().Message}";
        }

        return result;
    }

    private async Task<CheckResult> ProbeTcpAsync(Device device, CancellationToken cancellationToken)
    {
        var port = device.Port ?? 80;
        var result = new CheckResult
        {
            DeviceId = device.Id,
            TimestampUtc = DateTime.UtcNow,
            PacketsSent = 1
        };

        try
        {
            var cleanHost = ExtractHostName(device.Host);
            result.ResolvedIp = await ResolveIpSafeAsync(cleanHost, cancellationToken);

            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(device.TimeoutMs);

            var sw = Stopwatch.StartNew();
            await client.ConnectAsync(cleanHost, port, timeoutCts.Token);
            sw.Stop();

            var latency = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
            result.LatencyMs = latency;
            result.MinLatencyMs = latency;
            result.MaxLatencyMs = latency;
            result.JitterMs = 0;
            result.PacketsReceived = 1;
            result.PacketLossPercent = 0;
            result.QualityLabel = EvaluateQuality(latency, 0, 0);
            result.Status = latency > device.LatencyWarningMs ? DeviceStatus.Warning : DeviceStatus.Online;
            result.Message = result.Status == DeviceStatus.Warning
                ? $"TCP :{port} Open (High latency: {latency:0.##} ms)"
                : $"TCP :{port} Connected in {latency:0.##} ms";
        }
        catch (OperationCanceledException)
        {
            result.Status = DeviceStatus.Offline;
            result.PacketLossPercent = 100;
            result.QualityLabel = "Mất kết nối";
            result.Message = $"TCP :{port} Timeout after {device.TimeoutMs} ms";
        }
        catch (Exception ex)
        {
            result.Status = DeviceStatus.Offline;
            result.PacketLossPercent = 100;
            result.QualityLabel = "Mất kết nối";
            result.Message = $"TCP :{port} Error: {ex.GetBaseException().Message}";
        }

        return result;
    }

    private async Task<CheckResult> ProbeHttpAsync(Device device, CancellationToken cancellationToken)
    {
        var result = new CheckResult
        {
            DeviceId = device.Id,
            TimestampUtc = DateTime.UtcNow,
            PacketsSent = 1
        };

        try
        {
            var url = BuildHttpUrl(device.Host, device.Port, device.HttpPath);
            var uri = new Uri(url);
            result.ResolvedIp = await ResolveIpSafeAsync(uri.Host, cancellationToken);

            var client = _httpClientFactory.CreateClient("NetworkProbe");
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(device.TimeoutMs);

            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            var sw = Stopwatch.StartNew();
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            sw.Stop();

            var latency = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
            var code = (int)response.StatusCode;
            result.LatencyMs = latency;
            result.MinLatencyMs = latency;
            result.MaxLatencyMs = latency;
            result.JitterMs = 0;
            result.HttpStatusCode = code;

            if (code is >= 200 and < 400)
            {
                result.PacketsReceived = 1;
                result.PacketLossPercent = 0;
                result.QualityLabel = EvaluateQuality(latency, 0, 0);
                result.Status = latency > device.LatencyWarningMs ? DeviceStatus.Warning : DeviceStatus.Online;
                result.Message = $"HTTP {code} {response.ReasonPhrase} in {latency:0.##} ms";
            }
            else
            {
                result.Status = DeviceStatus.Offline;
                result.PacketLossPercent = 100;
                result.QualityLabel = "Lỗi dịch vụ";
                result.Message = $"HTTP Error {code} {response.ReasonPhrase} ({latency:0.##} ms)";
            }
        }
        catch (TaskCanceledException)
        {
            result.Status = DeviceStatus.Offline;
            result.PacketLossPercent = 100;
            result.QualityLabel = "Mất kết nối";
            result.Message = $"HTTP Timeout after {device.TimeoutMs} ms";
        }
        catch (Exception ex)
        {
            result.Status = DeviceStatus.Offline;
            result.PacketLossPercent = 100;
            result.QualityLabel = "Mất kết nối";
            result.Message = $"HTTP Error: {ex.GetBaseException().Message}";
        }

        return result;
    }

    public static double CalculateJitter(IReadOnlyList<double> rtts)
    {
        if (rtts.Count < 2) return 0;
        double diffSum = 0;
        for (var i = 1; i < rtts.Count; i++)
        {
            diffSum += Math.Abs(rtts[i] - rtts[i - 1]);
        }
        return Math.Round(diffSum / (rtts.Count - 1), 2);
    }

    public static string EvaluateQuality(double avgLatencyMs, double jitterMs, double packetLossPercent)
    {
        if (packetLossPercent >= 100) return "Mất kết nối";
        if (packetLossPercent >= 25 || avgLatencyMs > 250 || jitterMs > 50) return "Kém";
        if (packetLossPercent > 0 || avgLatencyMs > 120 || jitterMs > 20) return "Trung bình";
        if (avgLatencyMs <= 35 && jitterMs <= 5) return "Xuất sắc";
        return "Tốt";
    }

    private static string ExtractHostName(string rawHost)
    {
        if (Uri.TryCreate(rawHost, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            return uri.Host;
        }
        return rawHost.Trim();
    }

    private static string BuildHttpUrl(string host, int? port, string? path)
    {
        var trimmed = host.Trim();
        if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = $"http://{trimmed}";
        }

        var builder = new UriBuilder(trimmed);
        if (port.HasValue && port.Value > 0)
        {
            builder.Port = port.Value;
        }
        if (!string.IsNullOrWhiteSpace(path))
        {
            builder.Path = path.StartsWith('/') ? path : "/" + path;
        }
        return builder.Uri.ToString();
    }

    private static async Task<string?> ResolveIpSafeAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(host, out var ip))
        {
            return ip.ToString();
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            var ipv4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            return (ipv4 ?? addresses.FirstOrDefault())?.ToString();
        }
        catch
        {
            return null;
        }
    }
}
