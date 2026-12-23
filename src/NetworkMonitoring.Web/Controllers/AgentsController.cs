using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AgentsController : ControllerBase
{
    private readonly IRemoteAgentStore _agentStore;
    private readonly IRealtimeBroadcaster _broadcaster;
    private readonly IAuditLogService _auditLog;

    public AgentsController(IRemoteAgentStore agentStore, IRealtimeBroadcaster broadcaster, IAuditLogService auditLog)
    {
        _agentStore = agentStore;
        _broadcaster = broadcaster;
        _auditLog = auditLog;
    }

    [HttpGet]
    [Authorize]
    public ActionResult<IReadOnlyList<RemoteAgentNode>> GetAll() => Ok(_agentStore.GetAgents());

    [HttpPost("heartbeat")]
    [AllowAnonymous]
    public async Task<ActionResult<RemoteAgentNode>> Heartbeat([FromBody] RemoteAgentHeartbeat heartbeat, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(heartbeat.Hostname) && string.IsNullOrWhiteSpace(heartbeat.AgentId))
            return BadRequest(new { message = "Hostname or AgentId is required." });

        if (string.IsNullOrWhiteSpace(heartbeat.IpAddress) || heartbeat.IpAddress == "-")
            heartbeat.IpAddress = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "-";

        var updated = _agentStore.RecordHeartbeat(heartbeat);
        await _broadcaster.BroadcastSummaryAsync(ct);
        return Ok(updated);
    }

    [HttpGet("{agentId}/history")]
    [Authorize]
    public ActionResult<IReadOnlyList<RemoteAgentSample>> GetHistory(string agentId, [FromQuery] int limit = 60) =>
        Ok(_agentStore.GetAgentHistory(agentId, limit));

    [HttpDelete("{agentId}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(string agentId, CancellationToken ct)
    {
        if (!_agentStore.RemoveAgent(agentId)) return NotFound(new { message = "Agent not found" });

        var user = User.FindFirstValue(ClaimTypes.Name) ?? "admin";
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "Admin";
        var ip = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "-";
        _auditLog.Log(user, role, "DELETE_AGENT", agentId, "Xóa Remote Agent khỏi hệ thống", ip);

        await _broadcaster.BroadcastSummaryAsync(ct);
        return NoContent();
    }
}
