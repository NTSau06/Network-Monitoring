using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DevicesController : ControllerBase
{
    private readonly IDataStore _store;
    private readonly MonitoringBackgroundService _worker;

    public DevicesController(IDataStore store, MonitoringBackgroundService worker)
    {
        _store = store;
        _worker = worker;
    }

    [HttpGet]
    public ActionResult<IReadOnlyList<Device>> GetAll()
    {
        return Ok(_store.GetDevices());
    }

    [HttpGet("{id}")]
    public ActionResult<Device> GetById(string id)
    {
        var device = _store.GetDevice(id);
        return device is null ? NotFound(new { message = "Device not found" }) : Ok(device);
    }

    [HttpPost]
    public async Task<ActionResult<Device>> Create([FromBody] CreateDeviceRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Host))
        {
            return BadRequest(new { message = "Name and Host are required." });
        }

        if (request.Protocol == MonitorProtocol.TCP && (request.Port is null or < 1 or > 65535))
        {
            return BadRequest(new { message = "TCP protocol requires a valid port (1-65535)." });
        }

        var device = new Device
        {
            Name = request.Name.Trim(),
            Host = request.Host.Trim(),
            Group = string.IsNullOrWhiteSpace(request.Group) ? "General" : request.Group.Trim(),
            Protocol = request.Protocol,
            Port = request.Port,
            HttpPath = request.HttpPath,
            LatencyWarningMs = Math.Max(10, request.LatencyWarningMs),
            TimeoutMs = Math.Clamp(request.TimeoutMs, 500, 15000),
            PingCount = Math.Clamp(request.PingCount <= 0 ? 4 : request.PingCount, 1, 10),
            Enabled = request.Enabled
        };

        var created = _store.AddDevice(device);

        if (created.Enabled)
        {
            await _worker.CheckSingleDeviceAsync(created, ct);
            created = _store.GetDevice(created.Id) ?? created;
        }

        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<Device>> Update(string id, [FromBody] CreateDeviceRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Host))
        {
            return BadRequest(new { message = "Name and Host are required." });
        }

        if (request.Protocol == MonitorProtocol.TCP && (request.Port is null or < 1 or > 65535))
        {
            return BadRequest(new { message = "TCP protocol requires a valid port (1-65535)." });
        }

        var updated = _store.UpdateDevice(id, request);
        if (updated is null) return NotFound(new { message = "Device not found" });

        if (updated.Enabled)
        {
            await _worker.CheckSingleDeviceAsync(updated, ct);
            updated = _store.GetDevice(id) ?? updated;
        }

        return Ok(updated);
    }

    [HttpPost("{id}/toggle")]
    public async Task<ActionResult<Device>> Toggle(string id, CancellationToken ct)
    {
        var current = _store.GetDevice(id);
        if (current is null) return NotFound(new { message = "Device not found" });

        var updated = _store.SetDeviceEnabled(id, !current.Enabled);
        if (updated is null) return NotFound();

        if (updated.Enabled)
        {
            await _worker.CheckSingleDeviceAsync(updated, ct);
            updated = _store.GetDevice(id) ?? updated;
        }

        return Ok(updated);
    }

    [HttpDelete("{id}")]
    public IActionResult Delete(string id)
    {
        return _store.DeleteDevice(id) ? NoContent() : NotFound(new { message = "Device not found" });
    }

    [HttpPost("{id}/check")]
    public async Task<ActionResult<CheckResult>> CheckNow(string id, CancellationToken ct)
    {
        var device = _store.GetDevice(id);
        if (device is null) return NotFound(new { message = "Device not found" });

        var result = await _worker.CheckSingleDeviceAsync(device, ct);
        return Ok(result);
    }

    [HttpGet("{id}/history")]
    public ActionResult<IReadOnlyList<CheckResult>> GetHistory(string id, [FromQuery] int limit = 60)
    {
        var device = _store.GetDevice(id);
        if (device is null) return NotFound(new { message = "Device not found" });

        return Ok(_store.GetDeviceHistory(id, limit));
    }
}
