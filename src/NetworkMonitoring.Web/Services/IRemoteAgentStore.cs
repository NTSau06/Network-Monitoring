using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface IRemoteAgentStore
{
    RemoteAgentNode RecordHeartbeat(RemoteAgentHeartbeat heartbeat);
    IReadOnlyList<RemoteAgentNode> GetAgents();
    IReadOnlyList<RemoteAgentSample> GetAgentHistory(string agentId, int limit = 60);
    bool RemoveAgent(string agentId);
}
