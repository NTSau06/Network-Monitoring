using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AgentsController : ControllerBase
{
    private readonly IRemoteAgentStore _agentStore;

    public AgentsController(IRemoteAgentStore agentStore)
    {
        _agentStore = agentStore;
    }

    [HttpGet]
    public ActionResult<IReadOnlyList<RemoteAgentNode>> GetAll()
    {
        return Ok(_agentStore.GetAgents());
    }

    [HttpPost("heartbeat")]
    public ActionResult<RemoteAgentNode> Heartbeat([FromBody] RemoteAgentHeartbeat heartbeat)
    {
        if (string.IsNullOrWhiteSpace(heartbeat.Hostname) && string.IsNullOrWhiteSpace(heartbeat.AgentId))
        {
            return BadRequest(new { message = "Hostname or AgentId is required." });
        }

        if (string.IsNullOrWhiteSpace(heartbeat.IpAddress) || heartbeat.IpAddress == "-")
        {
            heartbeat.IpAddress = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "-";
        }

        var updated = _agentStore.RecordHeartbeat(heartbeat);
        return Ok(updated);
    }

    [HttpGet("{agentId}/history")]
    public ActionResult<IReadOnlyList<RemoteAgentSample>> GetHistory(string agentId, [FromQuery] int limit = 60)
    {
        return Ok(_agentStore.GetAgentHistory(agentId, limit));
    }

    [HttpDelete("{agentId}")]
    public IActionResult Delete(string agentId)
    {
        return _agentStore.RemoveAgent(agentId) ? NoContent() : NotFound(new { message = "Agent not found" });
    }
}
