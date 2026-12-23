using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin")]
public class AuditController : ControllerBase
{
    private readonly IAuditLogService _auditLog;

    public AuditController(IAuditLogService auditLog)
    {
        _auditLog = auditLog;
    }

    [HttpGet]
    public ActionResult<IReadOnlyList<AuditLogEntry>> GetLogs([FromQuery] int limit = 100)
    {
        return Ok(_auditLog.GetEntries(limit));
    }
}
