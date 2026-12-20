using System.Net.Http.Json;
using System.Text.Json;
using NetworkMonitoring.Agent;

Console.OutputEncoding = System.Text.Encoding.UTF8;

var config = LoadConfig(args);
var agentId = string.IsNullOrWhiteSpace(config.AgentId)
    ? $"agent-{Environment.MachineName.ToLowerInvariant()}"
    : config.AgentId.Trim();
var displayName = string.IsNullOrWhiteSpace(config.DisplayName)
    ? Environment.MachineName
    : config.DisplayName.Trim();
var interval = Math.Clamp(config.IntervalSeconds, 2, 60);
var endpoint = config.ServerUrl.TrimEnd('/') + "/api/agents/heartbeat";

Console.WriteLine("============================================================");
Console.WriteLine("  NetPulse Remote Monitoring Agent v2.0");
Console.WriteLine("============================================================");
Console.WriteLine($"  Agent ID    : {agentId}");
Console.WriteLine($"  Tên hiển thị: {displayName}");
Console.WriteLine($"  Máy chủ đích: {endpoint}");
Console.WriteLine($"  Chu kỳ gửi  : {interval} giây");
Console.WriteLine("  Nhấn Ctrl+C để dừng Agent.");
Console.WriteLine("============================================================\n");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
    Console.WriteLine("\nĐang dừng NetPulse Agent...");
};

using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
var collector = new SystemMetricsCollector();

// Warm up CPU and NIC baselines before first report
collector.Collect(agentId, displayName);
await Task.Delay(1000, cts.Token).ContinueWith(_ => { });

using var timer = new PeriodicTimer(TimeSpan.FromSeconds(interval));
while (!cts.IsCancellationRequested)
{
    try
    {
        var payload = collector.Collect(agentId, displayName);
        var response = await http.PostAsJsonAsync(endpoint, payload, cts.Token);
        if (response.IsSuccessStatusCode)
        {
            Console.WriteLine(
                $"[{DateTime.Now:HH:mm:ss}] OK  | IP: {payload.IpAddress,-15} | CPU: {payload.CpuUsagePercent,5:0.0}% | " +
                $"RAM: {payload.MemoryUsagePercent,5:0.0}% ({payload.MemoryUsedMb:0}/{payload.MemoryTotalMb:0} MB) | " +
                $"RX: {payload.TotalRxKBps,7:0.0} KB/s | TX: {payload.TotalTxKBps,7:0.0} KB/s");
        }
        else
        {
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] ERR | Server trả về HTTP {(int)response.StatusCode}");
        }
    }
    catch (OperationCanceledException)
    {
        break;
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] ERR | Không thể kết nối tới {endpoint}: {ex.Message}");
    }

    try
    {
        await timer.WaitForNextTickAsync(cts.Token);
    }
    catch (OperationCanceledException)
    {
        break;
    }
}

static AgentConfig LoadConfig(string[] args)
{
    var cfg = new AgentConfig();
    var configPath = Path.Combine(AppContext.BaseDirectory, "agent-config.json");
    if (File.Exists(configPath))
    {
        try
        {
            var loaded = JsonSerializer.Deserialize<AgentConfig>(
                File.ReadAllText(configPath),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (loaded is not null) cfg = loaded;
        }
        catch { }
    }

    for (var i = 0; i < args.Length; i++)
    {
        if (args[i].Equals("--server", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            cfg.ServerUrl = args[++i];
        else if (args[i].Equals("--name", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            cfg.DisplayName = args[++i];
        else if (args[i].Equals("--id", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            cfg.AgentId = args[++i];
        else if (args[i].Equals("--interval", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[i + 1], out var sec))
        {
            cfg.IntervalSeconds = sec;
            i++;
        }
    }

    return cfg;
}
