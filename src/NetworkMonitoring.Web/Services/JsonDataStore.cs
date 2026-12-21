using System.Net.NetworkInformation;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class JsonDataStore : IDataStore
{
    private readonly object _sync = new();
    private readonly MonitoringOptions _options;
    private readonly ILogger<JsonDataStore> _logger;
    private readonly string _devicesFile;
    private readonly string _alertsFile;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly List<Device> _devices = new();
    private readonly Dictionary<string, LinkedList<CheckResult>> _history = new();
    private readonly LinkedList<AlertEvent> _alerts = new();

    public JsonDataStore(IOptions<MonitoringOptions> options, IHostEnvironment env, ILogger<JsonDataStore> logger)
    {
        _options = options.Value;
        _logger = logger;

        var dataDir = Path.IsPathRooted(_options.DataDirectory)
            ? _options.DataDirectory
            : Path.Combine(env.ContentRootPath, _options.DataDirectory);

        Directory.CreateDirectory(dataDir);
        _devicesFile = Path.Combine(dataDir, "devices.json");
        _alertsFile = Path.Combine(dataDir, "alerts.json");

        LoadInitialData();
    }

    private void LoadInitialData()
    {
        lock (_sync)
        {
            if (File.Exists(_devicesFile))
            {
                try
                {
                    var json = File.ReadAllText(_devicesFile);
                    var loaded = JsonSerializer.Deserialize<List<Device>>(json, _jsonOptions);
                    if (loaded is { Count: > 0 })
                    {
                        _devices.AddRange(loaded);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not deserialize devices.json; seeding default targets.");
                }
            }

            if (_devices.Count == 0)
            {
                SeedDefaultDevices();
                PersistDevicesUnsafe();
            }

            foreach (var d in _devices)
            {
                _history[d.Id] = new LinkedList<CheckResult>();
            }

            if (File.Exists(_alertsFile))
            {
                try
                {
                    var json = File.ReadAllText(_alertsFile);
                    var loadedAlerts = JsonSerializer.Deserialize<List<AlertEvent>>(json, _jsonOptions);
                    if (loadedAlerts is { Count: > 0 })
                    {
                        foreach (var a in loadedAlerts.Take(_options.MaxAlerts))
                        {
                            _alerts.AddLast(a);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Could not deserialize alerts.json.");
                }
            }
        }
    }

    private void SeedDefaultDevices()
    {
        var isCloudMode = string.Equals(
            Environment.GetEnvironmentVariable("CLOUD_MODE"),
            "true",
            StringComparison.OrdinalIgnoreCase);

        if (isCloudMode)
        {
            var port = Environment.GetEnvironmentVariable("PORT") ?? "7860";
            _devices.Add(new Device
            {
                Id = "dev-self",
                Name = "NetPulse Cloud Health",
                Host = $"http://127.0.0.1:{port}/health",
                Group = "Cloud Host",
                Protocol = MonitorProtocol.HTTP,
                LatencyWarningMs = 150,
                TimeoutMs = 3000
            });
            _devices.Add(new Device
            {
                Id = "dev-cf443",
                Name = "Cloudflare Edge (TCP:443)",
                Host = "1.1.1.1",
                Group = "TCP Services",
                Protocol = MonitorProtocol.TCP,
                Port = 443,
                LatencyWarningMs = 180,
                TimeoutMs = 3000
            });
            _devices.Add(new Device
            {
                Id = "dev-gdns53",
                Name = "Google DNS (TCP:53)",
                Host = "8.8.8.8",
                Group = "Internet DNS",
                Protocol = MonitorProtocol.TCP,
                Port = 53,
                LatencyWarningMs = 180,
                TimeoutMs = 3000
            });
            _devices.Add(new Device
            {
                Id = "dev-google",
                Name = "Google Web Endpoint",
                Host = "https://www.google.com",
                Group = "Web Services",
                Protocol = MonitorProtocol.HTTP,
                LatencyWarningMs = 500,
                TimeoutMs = 4000
            });
            _devices.Add(new Device
            {
                Id = "dev-github",
                Name = "GitHub Web Endpoint",
                Host = "https://github.com",
                Group = "Web Services",
                Protocol = MonitorProtocol.HTTP,
                LatencyWarningMs = 600,
                TimeoutMs = 4000
            });
            _devices.Add(new Device
            {
                Id = "dev-cfweb",
                Name = "Cloudflare Web Endpoint",
                Host = "https://www.cloudflare.com",
                Group = "Web Services",
                Protocol = MonitorProtocol.HTTP,
                LatencyWarningMs = 500,
                TimeoutMs = 4000
            });
            return;
        }

        var gatewayIp = DetectDefaultGateway();

        _devices.Add(new Device
        {
            Id = "dev-local",
            Name = "Localhost Loopback",
            Host = "127.0.0.1",
            Group = "Local",
            Protocol = MonitorProtocol.ICMP,
            LatencyWarningMs = 15,
            TimeoutMs = 1500
        });

        if (!string.IsNullOrWhiteSpace(gatewayIp))
        {
            _devices.Add(new Device
            {
                Id = "dev-gw",
                Name = "Default Gateway (Router)",
                Host = gatewayIp,
                Group = "LAN Core",
                Protocol = MonitorProtocol.ICMP,
                LatencyWarningMs = 30,
                TimeoutMs = 2000
            });
        }

        _devices.Add(new Device
        {
            Id = "dev-gdns",
            Name = "Google Public DNS",
            Host = "8.8.8.8",
            Group = "Internet DNS",
            Protocol = MonitorProtocol.ICMP,
            LatencyWarningMs = 120,
            TimeoutMs = 3000
        });

        _devices.Add(new Device
        {
            Id = "dev-cfdns",
            Name = "Cloudflare DNS",
            Host = "1.1.1.1",
            Group = "Internet DNS",
            Protocol = MonitorProtocol.ICMP,
            LatencyWarningMs = 120,
            TimeoutMs = 3000
        });

        _devices.Add(new Device
        {
            Id = "dev-tcp443",
            Name = "Cloudflare HTTPS Port",
            Host = "1.1.1.1",
            Group = "TCP Services",
            Protocol = MonitorProtocol.TCP,
            Port = 443,
            LatencyWarningMs = 180,
            TimeoutMs = 3000
        });

        _devices.Add(new Device
        {
            Id = "dev-web",
            Name = "Google Web Endpoint",
            Host = "https://www.google.com",
            Group = "Web Services",
            Protocol = MonitorProtocol.HTTP,
            LatencyWarningMs = 500,
            TimeoutMs = 4000
        });
    }

    private static string? DetectDefaultGateway()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                         && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                ?.ToString();
        }
        catch
        {
            return null;
        }
    }

    public IReadOnlyList<Device> GetDevices()
    {
        lock (_sync)
        {
            return _devices.Select(CloneDevice).ToList();
        }
    }

    public Device? GetDevice(string id)
    {
        lock (_sync)
        {
            var found = _devices.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            return found is null ? null : CloneDevice(found);
        }
    }

    public Device AddDevice(Device device)
    {
        lock (_sync)
        {
            if (string.IsNullOrWhiteSpace(device.Id))
            {
                device.Id = "dev-" + Guid.NewGuid().ToString("N")[..6];
            }
            device.CreatedAtUtc = DateTime.UtcNow;
            _devices.Add(device);
            _history[device.Id] = new LinkedList<CheckResult>();
            PersistDevicesUnsafe();
            return CloneDevice(device);
        }
    }

    public Device? UpdateDevice(string id, CreateDeviceRequest request)
    {
        lock (_sync)
        {
            var existing = _devices.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (existing is null) return null;

            existing.Name = request.Name.Trim();
            existing.Host = request.Host.Trim();
            existing.Group = string.IsNullOrWhiteSpace(request.Group) ? "General" : request.Group.Trim();
            existing.Protocol = request.Protocol;
            existing.Port = request.Port;
            existing.HttpPath = request.HttpPath;
            existing.LatencyWarningMs = Math.Max(10, request.LatencyWarningMs);
            existing.TimeoutMs = Math.Clamp(request.TimeoutMs, 500, 15000);
            existing.PingCount = Math.Clamp(request.PingCount <= 0 ? 4 : request.PingCount, 1, 10);
            existing.Enabled = request.Enabled;

            PersistDevicesUnsafe();
            return CloneDevice(existing);
        }
    }

    public Device? SetDeviceEnabled(string id, bool enabled)
    {
        lock (_sync)
        {
            var existing = _devices.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (existing is null) return null;
            existing.Enabled = enabled;
            if (!enabled)
            {
                existing.Status = DeviceStatus.Unknown;
                existing.QualityLabel = "Tạm dừng";
                existing.LastMessage = "Đã tạm dừng giám sát";
            }
            PersistDevicesUnsafe();
            return CloneDevice(existing);
        }
    }

    public bool DeleteDevice(string id)
    {
        lock (_sync)
        {
            var removed = _devices.RemoveAll(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                _history.Remove(id);
                PersistDevicesUnsafe();
            }
            return removed;
        }
    }

    public void RecordCheckResult(Device device, CheckResult result)
    {
        lock (_sync)
        {
            var existing = _devices.FirstOrDefault(d => d.Id == device.Id);
            if (existing is null) return;

            if (!_history.TryGetValue(existing.Id, out var list))
            {
                list = new LinkedList<CheckResult>();
                _history[existing.Id] = list;
            }

            list.AddLast(result);
            while (list.Count > _options.MaxHistoryPerDevice)
            {
                list.RemoveFirst();
            }

            existing.Status = result.Status;
            existing.LastLatencyMs = result.LatencyMs;
            existing.LastMinLatencyMs = result.MinLatencyMs;
            existing.LastMaxLatencyMs = result.MaxLatencyMs;
            existing.LastJitterMs = result.JitterMs;
            existing.LastPacketLossPercent = result.PacketLossPercent;
            existing.QualityLabel = result.QualityLabel;
            existing.LastMessage = result.Message;
            existing.ResolvedIp = result.ResolvedIp ?? existing.ResolvedIp;
            existing.LastCheckedUtc = result.TimestampUtc;
            existing.ConsecutiveFailures = result.Status == DeviceStatus.Offline
                ? existing.ConsecutiveFailures + 1
                : 0;

            var total = list.Count;
            var upCount = list.Count(r => r.Status is DeviceStatus.Online or DeviceStatus.Warning);
            existing.UptimePercent = total == 0 ? 100.0 : Math.Round((double)upCount / total * 100.0, 2);
        }
    }

    public IReadOnlyList<CheckResult> GetDeviceHistory(string deviceId, int limit = 60)
    {
        lock (_sync)
        {
            if (!_history.TryGetValue(deviceId, out var list))
            {
                return Array.Empty<CheckResult>();
            }
            return list.TakeLast(Math.Clamp(limit, 1, _options.MaxHistoryPerDevice)).ToList();
        }
    }

    public IReadOnlyList<AlertEvent> GetAlerts(bool unacknowledgedOnly = false, int limit = 50)
    {
        lock (_sync)
        {
            IEnumerable<AlertEvent> query = _alerts;
            if (unacknowledgedOnly)
            {
                query = query.Where(a => !a.Acknowledged);
            }
            return query.Take(Math.Clamp(limit, 1, _options.MaxAlerts)).ToList();
        }
    }

    public AlertEvent AddAlert(AlertEvent alert)
    {
        lock (_sync)
        {
            _alerts.AddFirst(alert);
            while (_alerts.Count > _options.MaxAlerts)
            {
                _alerts.RemoveLast();
            }
            PersistAlertsUnsafe();
            return alert;
        }
    }

    public bool AcknowledgeAlert(string alertId)
    {
        lock (_sync)
        {
            var alert = _alerts.FirstOrDefault(a => a.Id.Equals(alertId, StringComparison.OrdinalIgnoreCase));
            if (alert is null) return false;
            alert.Acknowledged = true;
            alert.AcknowledgedAtUtc = DateTime.UtcNow;
            PersistAlertsUnsafe();
            return true;
        }
    }

    public int AcknowledgeAllAlerts()
    {
        lock (_sync)
        {
            var count = 0;
            var now = DateTime.UtcNow;
            foreach (var alert in _alerts.Where(a => !a.Acknowledged))
            {
                alert.Acknowledged = true;
                alert.AcknowledgedAtUtc = now;
                count++;
            }
            if (count > 0) PersistAlertsUnsafe();
            return count;
        }
    }

    private void PersistDevicesUnsafe()
    {
        try
        {
            var json = JsonSerializer.Serialize(_devices, _jsonOptions);
            File.WriteAllText(_devicesFile, json);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save devices.json");
        }
    }

    private void PersistAlertsUnsafe()
    {
        try
        {
            var json = JsonSerializer.Serialize(_alerts.ToList(), _jsonOptions);
            File.WriteAllText(_alertsFile, json);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save alerts.json");
        }
    }

    private static Device CloneDevice(Device d) => new()
    {
        Id = d.Id,
        Name = d.Name,
        Host = d.Host,
        Group = d.Group,
        Protocol = d.Protocol,
        Port = d.Port,
        HttpPath = d.HttpPath,
        LatencyWarningMs = d.LatencyWarningMs,
        TimeoutMs = d.TimeoutMs,
        PingCount = d.PingCount,
        Enabled = d.Enabled,
        CreatedAtUtc = d.CreatedAtUtc,
        Status = d.Status,
        LastLatencyMs = d.LastLatencyMs,
        LastMinLatencyMs = d.LastMinLatencyMs,
        LastMaxLatencyMs = d.LastMaxLatencyMs,
        LastJitterMs = d.LastJitterMs,
        LastPacketLossPercent = d.LastPacketLossPercent,
        QualityLabel = d.QualityLabel,
        LastMessage = d.LastMessage,
        ResolvedIp = d.ResolvedIp,
        LastCheckedUtc = d.LastCheckedUtc,
        ConsecutiveFailures = d.ConsecutiveFailures,
        UptimePercent = d.UptimePercent
    };
}
