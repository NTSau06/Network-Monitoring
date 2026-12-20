using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace NetworkMonitoring.Agent;

public class SystemMetricsCollector
{
    private readonly record struct NicSnapshot(long RxBytes, long TxBytes, DateTime AtUtc);
    private readonly Dictionary<string, NicSnapshot> _prevNics = new();

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuBaseline;

    public AgentHeartbeatPayload Collect(string agentId, string displayName)
    {
        var now = DateTime.UtcNow;
        var cpu = ReadCpuUsagePercent();
        var (usedMb, totalMb, memPct) = ReadMemoryStats();
        var (primaryIp, totalRx, totalTx, nics) = ReadNetworkStats(now);

        return new AgentHeartbeatPayload
        {
            AgentId = agentId,
            DisplayName = displayName,
            Hostname = Environment.MachineName,
            IpAddress = primaryIp,
            OsDescription = RuntimeInformation.OSDescription.Trim(),
            CpuUsagePercent = cpu,
            MemoryUsedMb = usedMb,
            MemoryTotalMb = totalMb,
            MemoryUsagePercent = memPct,
            TotalRxKBps = totalRx,
            TotalTxKBps = totalTx,
            UptimeSeconds = Environment.TickCount64 / 1000,
            TimestampUtc = now,
            Interfaces = nics
        };
    }

    private (string PrimaryIp, double TotalRxKBps, double TotalTxKBps, List<AgentNicSampleDto> Nics) ReadNetworkStats(DateTime now)
    {
        string primaryIp = "-";
        double totalRx = 0;
        double totalTx = 0;
        var list = new List<AgentNicSampleDto>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            try
            {
                var ipProps = nic.GetIPProperties();
                var ipv4 = ipProps.UnicastAddresses
                    .FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork)
                    ?.Address.ToString() ?? "-";

                if (primaryIp == "-" && ipv4 != "-" && !ipv4.StartsWith("169.254."))
                {
                    primaryIp = ipv4;
                }

                var stats = nic.GetIPStatistics();
                double rxKBps = 0;
                double txKBps = 0;

                if (_prevNics.TryGetValue(nic.Id, out var prev))
                {
                    var sec = (now - prev.AtUtc).TotalSeconds;
                    if (sec > 0.2)
                    {
                        rxKBps = Math.Round(Math.Max(0, stats.BytesReceived - prev.RxBytes) / 1024.0 / sec, 2);
                        txKBps = Math.Round(Math.Max(0, stats.BytesSent - prev.TxBytes) / 1024.0 / sec, 2);
                    }
                }

                _prevNics[nic.Id] = new NicSnapshot(stats.BytesReceived, stats.BytesSent, now);

                totalRx += rxKBps;
                totalTx += txKBps;

                list.Add(new AgentNicSampleDto
                {
                    Name = nic.Name,
                    IpAddress = ipv4,
                    RxKBps = rxKBps,
                    TxKBps = txKBps,
                    TotalBytesReceived = stats.BytesReceived,
                    TotalBytesSent = stats.BytesSent
                });
            }
            catch
            {
                // Ignore unsupported NIC counters
            }
        }

        return (primaryIp, Math.Round(totalRx, 2), Math.Round(totalTx, 2), list);
    }

    private double ReadCpuUsagePercent()
    {
        if (OperatingSystem.IsWindows())
        {
            if (GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            {
                var idle = FileTimeToUInt64(idleFt);
                var kernel = FileTimeToUInt64(kernelFt);
                var user = FileTimeToUInt64(userFt);

                if (!_hasCpuBaseline)
                {
                    _prevIdle = idle;
                    _prevKernel = kernel;
                    _prevUser = user;
                    _hasCpuBaseline = true;
                    return 0;
                }

                var deltaIdle = idle - _prevIdle;
                var deltaKernel = kernel - _prevKernel;
                var deltaUser = user - _prevUser;
                _prevIdle = idle;
                _prevKernel = kernel;
                _prevUser = user;

                var total = deltaKernel + deltaUser;
                if (total == 0) return 0;

                var busy = total > deltaIdle ? total - deltaIdle : 0;
                return Math.Round((double)busy / total * 100.0, 1);
            }
        }
        else if (OperatingSystem.IsLinux() && File.Exists("/proc/stat"))
        {
            try
            {
                var line = File.ReadLines("/proc/stat").FirstOrDefault(l => l.StartsWith("cpu "));
                if (!string.IsNullOrWhiteSpace(line))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(ulong.Parse).ToArray();
                    if (parts.Length >= 4)
                    {
                        var idle = parts[3] + (parts.Length > 4 ? parts[4] : 0);
                        ulong total = 0;
                        foreach (var v in parts) total += v;

                        if (!_hasCpuBaseline)
                        {
                            _prevIdle = idle;
                            _prevKernel = total;
                            _hasCpuBaseline = true;
                            return 0;
                        }

                        var dIdle = idle - _prevIdle;
                        var dTotal = total - _prevKernel;
                        _prevIdle = idle;
                        _prevKernel = total;
                        if (dTotal == 0) return 0;
                        return Math.Round((double)(dTotal - dIdle) / dTotal * 100.0, 1);
                    }
                }
            }
            catch { }
        }

        return 0;
    }

    private static (double UsedMb, double TotalMb, double Percent) ReadMemoryStats()
    {
        if (OperatingSystem.IsWindows())
        {
            var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
            {
                var totalMb = mem.ullTotalPhys / (1024.0 * 1024.0);
                var availMb = mem.ullAvailPhys / (1024.0 * 1024.0);
                var usedMb = Math.Max(0, totalMb - availMb);
                var pct = usedMb / totalMb * 100.0;
                return (Math.Round(usedMb, 1), Math.Round(totalMb, 1), Math.Round(pct, 1));
            }
        }
        else if (OperatingSystem.IsLinux() && File.Exists("/proc/meminfo"))
        {
            try
            {
                double totalKb = 0, availKb = 0;
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemTotal:"))
                        totalKb = double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
                    else if (line.StartsWith("MemAvailable:"))
                        availKb = double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
                }
                if (totalKb > 0)
                {
                    var totalMb = totalKb / 1024.0;
                    var usedMb = Math.Max(0, (totalKb - availKb) / 1024.0);
                    return (Math.Round(usedMb, 1), Math.Round(totalMb, 1), Math.Round(usedMb / totalMb * 100.0, 1));
                }
            }
            catch { }
        }

        return (0, 0, 0);
    }

    private static ulong FileTimeToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}

public class AgentConfig
{
    public string ServerUrl { get; set; } = "http://localhost:5080";
    public string DisplayName { get; set; } = "";
    public string AgentId { get; set; } = "";
    public int IntervalSeconds { get; set; } = 5;
}

public class AgentNicSampleDto
{
    public string Name { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
    public double RxKBps { get; set; }
    public double TxKBps { get; set; }
    public long TotalBytesReceived { get; set; }
    public long TotalBytesSent { get; set; }
}

public class AgentHeartbeatPayload
{
    public string AgentId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "-";
    public string OsDescription { get; set; } = string.Empty;
    public double CpuUsagePercent { get; set; }
    public double MemoryUsedMb { get; set; }
    public double MemoryTotalMb { get; set; }
    public double MemoryUsagePercent { get; set; }
    public double TotalRxKBps { get; set; }
    public double TotalTxKBps { get; set; }
    public long UptimeSeconds { get; set; }
    public DateTime TimestampUtc { get; set; }
    public List<AgentNicSampleDto> Interfaces { get; set; } = new();
}
