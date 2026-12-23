using System.Text.Json;
using Microsoft.Extensions.Options;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface IAuditLogService
{
    void Log(string username, string role, string action, string target, string details, string ipAddress = "-");
    IReadOnlyList<AuditLogEntry> GetEntries(int limit = 100);
}

public class AuditLogService : IAuditLogService
{
    private readonly object _sync = new();
    private readonly string _auditFile;
    private readonly ILogger<AuditLogService> _logger;
    private readonly LinkedList<AuditLogEntry> _entries = new();
    private const int MaxEntries = 300;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public AuditLogService(IOptions<MonitoringOptions> options, IHostEnvironment env, ILogger<AuditLogService> logger)
    {
        _logger = logger;
        var opt = options.Value;
        var dataDir = Path.IsPathRooted(opt.DataDirectory)
            ? opt.DataDirectory
            : Path.Combine(env.ContentRootPath, opt.DataDirectory);

        Directory.CreateDirectory(dataDir);
        _auditFile = Path.Combine(dataDir, "audit-log.json");
        LoadFromDisk();
    }

    private void LoadFromDisk()
    {
        if (!File.Exists(_auditFile)) return;
        try
        {
            var loaded = JsonSerializer.Deserialize<List<AuditLogEntry>>(File.ReadAllText(_auditFile), _jsonOptions);
            if (loaded is { Count: > 0 })
            {
                foreach (var e in loaded.Take(MaxEntries))
                {
                    _entries.AddLast(e);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not deserialize audit-log.json");
        }
    }

    public void Log(string username, string role, string action, string target, string details, string ipAddress = "-")
    {
        var entry = new AuditLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Username = string.IsNullOrWhiteSpace(username) ? "anonymous" : username,
            Role = string.IsNullOrWhiteSpace(role) ? "-" : role,
            Action = action,
            Target = target,
            Details = details,
            IpAddress = ipAddress
        };

        lock (_sync)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > MaxEntries)
            {
                _entries.RemoveLast();
            }

            try
            {
                File.WriteAllText(_auditFile, JsonSerializer.Serialize(_entries.ToList(), _jsonOptions));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist audit-log.json");
            }
        }
    }

    public IReadOnlyList<AuditLogEntry> GetEntries(int limit = 100)
    {
        lock (_sync)
        {
            return _entries.Take(Math.Clamp(limit, 1, MaxEntries)).ToList();
        }
    }
}
