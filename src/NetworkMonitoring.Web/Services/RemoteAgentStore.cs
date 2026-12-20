using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class RemoteAgentStore : IRemoteAgentStore
{
    private readonly object _sync = new();
    private readonly AlertService _alertService;
    private readonly Dictionary<string, RemoteAgentNode> _agents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, LinkedList<RemoteAgentSample>> _history = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _highResourceAlerted = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan OnlineThreshold = TimeSpan.FromSeconds(25);
    private const int MaxSamples = 120;

    public RemoteAgentStore(AlertService alertService)
    {
        _alertService = alertService;
    }

    public RemoteAgentNode RecordHeartbeat(RemoteAgentHeartbeat hb)
    {
        var id = string.IsNullOrWhiteSpace(hb.AgentId)
            ? $"agent-{hb.Hostname.ToLowerInvariant()}"
            : hb.AgentId.Trim();

        var now = DateTime.UtcNow;
        RemoteAgentNode snapshot;
        bool triggerHighResAlert = false;
        bool triggerRecoveredAlert = false;

        lock (_sync)
        {
            if (!_agents.TryGetValue(id, out var node))
            {
                node = new RemoteAgentNode { AgentId = id };
                _agents[id] = node;
                _history[id] = new LinkedList<RemoteAgentSample>();
            }

            node.DisplayName = string.IsNullOrWhiteSpace(hb.DisplayName) ? hb.Hostname : hb.DisplayName.Trim();
            node.Hostname = hb.Hostname;
            node.IpAddress = string.IsNullOrWhiteSpace(hb.IpAddress) ? "-" : hb.IpAddress;
            node.OsDescription = hb.OsDescription;
            node.CpuUsagePercent = Math.Round(Math.Clamp(hb.CpuUsagePercent, 0, 100), 1);
            node.MemoryUsedMb = Math.Round(Math.Max(0, hb.MemoryUsedMb), 1);
            node.MemoryTotalMb = Math.Round(Math.Max(0, hb.MemoryTotalMb), 1);
            node.MemoryUsagePercent = Math.Round(Math.Clamp(hb.MemoryUsagePercent, 0, 100), 1);
            node.TotalRxKBps = Math.Round(Math.Max(0, hb.TotalRxKBps), 2);
            node.TotalTxKBps = Math.Round(Math.Max(0, hb.TotalTxKBps), 2);
            node.UptimeSeconds = Math.Max(0, hb.UptimeSeconds);
            node.LastSeenUtc = now;
            node.IsOnline = true;
            node.Interfaces = hb.Interfaces ?? new List<AgentNicSample>();

            var list = _history[id];
            list.AddLast(new RemoteAgentSample
            {
                TimestampUtc = now,
                CpuUsagePercent = node.CpuUsagePercent,
                MemoryUsagePercent = node.MemoryUsagePercent,
                TotalRxKBps = node.TotalRxKBps,
                TotalTxKBps = node.TotalTxKBps
            });
            while (list.Count > MaxSamples)
            {
                list.RemoveFirst();
            }

            var isHigh = node.CpuUsagePercent >= 90 || node.MemoryUsagePercent >= 90;
            var wasHigh = _highResourceAlerted.TryGetValue(id, out var prevHigh) && prevHigh;
            if (isHigh && !wasHigh)
            {
                _highResourceAlerted[id] = true;
                triggerHighResAlert = true;
            }
            else if (!isHigh && wasHigh)
            {
                _highResourceAlerted[id] = false;
                triggerRecoveredAlert = true;
            }

            snapshot = Clone(node, now);
        }

        if (triggerHighResAlert)
        {
            _alertService.CreateSystemAlert(
                snapshot.AgentId,
                snapshot.DisplayName,
                snapshot.IpAddress,
                AlertSeverity.Warning,
                $"Agent High Load: {snapshot.DisplayName}",
                $"Máy {snapshot.DisplayName} ({snapshot.IpAddress}) có tải cao: CPU {snapshot.CpuUsagePercent}%, RAM {snapshot.MemoryUsagePercent}%.");
        }
        else if (triggerRecoveredAlert)
        {
            _alertService.CreateSystemAlert(
                snapshot.AgentId,
                snapshot.DisplayName,
                snapshot.IpAddress,
                AlertSeverity.Info,
                $"Agent Normal: {snapshot.DisplayName}",
                $"Máy {snapshot.DisplayName} ({snapshot.IpAddress}) đã trở về mức tải bình thường (CPU {snapshot.CpuUsagePercent}%, RAM {snapshot.MemoryUsagePercent}%).");
        }

        return snapshot;
    }

    public IReadOnlyList<RemoteAgentNode> GetAgents()
    {
        var now = DateTime.UtcNow;
        lock (_sync)
        {
            return _agents.Values
                .Select(a => Clone(a, now))
                .OrderByDescending(a => a.IsOnline)
                .ThenBy(a => a.DisplayName)
                .ToList();
        }
    }

    public IReadOnlyList<RemoteAgentSample> GetAgentHistory(string agentId, int limit = 60)
    {
        lock (_sync)
        {
            if (!_history.TryGetValue(agentId, out var list))
            {
                return Array.Empty<RemoteAgentSample>();
            }
            return list.TakeLast(Math.Clamp(limit, 1, MaxSamples)).ToList();
        }
    }

    public bool RemoveAgent(string agentId)
    {
        lock (_sync)
        {
            _history.Remove(agentId);
            _highResourceAlerted.Remove(agentId);
            return _agents.Remove(agentId);
        }
    }

    private static RemoteAgentNode Clone(RemoteAgentNode n, DateTime now) => new()
    {
        AgentId = n.AgentId,
        DisplayName = n.DisplayName,
        Hostname = n.Hostname,
        IpAddress = n.IpAddress,
        OsDescription = n.OsDescription,
        IsOnline = (now - n.LastSeenUtc) <= OnlineThreshold,
        CpuUsagePercent = n.CpuUsagePercent,
        MemoryUsedMb = n.MemoryUsedMb,
        MemoryTotalMb = n.MemoryTotalMb,
        MemoryUsagePercent = n.MemoryUsagePercent,
        TotalRxKBps = n.TotalRxKBps,
        TotalTxKBps = n.TotalTxKBps,
        UptimeSeconds = n.UptimeSeconds,
        LastSeenUtc = n.LastSeenUtc,
        Interfaces = n.Interfaces.ToList()
    };
}
