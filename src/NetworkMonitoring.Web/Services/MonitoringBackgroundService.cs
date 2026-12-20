using Microsoft.Extensions.Options;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class MonitoringBackgroundService : BackgroundService
{
    private readonly IDataStore _store;
    private readonly INetworkProbeService _probeService;
    private readonly AlertService _alertService;
    private readonly MonitoringOptions _options;
    private readonly ILogger<MonitoringBackgroundService> _logger;

    public MonitoringBackgroundService(
        IDataStore store,
        INetworkProbeService probeService,
        AlertService alertService,
        IOptions<MonitoringOptions> options,
        ILogger<MonitoringBackgroundService> logger)
    {
        _store = store;
        _probeService = probeService;
        _alertService = alertService;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(3, _options.CheckIntervalSeconds));
        _logger.LogInformation("Network Monitoring Worker started. Check interval: {Interval}s", interval.TotalSeconds);

        // Run first sweep immediately on startup
        await RunMonitoringSweepAsync(stoppingToken);

        using var timer = new PeriodicTimer(interval);
        while (!stoppingToken.IsCancellationRequested && await timer.WaitForNextTickAsync(stoppingToken))
        {
            await RunMonitoringSweepAsync(stoppingToken);
        }
    }

    public async Task RunMonitoringSweepAsync(CancellationToken cancellationToken)
    {
        var devices = _store.GetDevices().Where(d => d.Enabled).ToList();
        if (devices.Count == 0) return;

        using var semaphore = new SemaphoreSlim(10);
        var tasks = devices.Select(async device =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                await CheckSingleDeviceAsync(device, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error probing device {DeviceId} ({Host})", device.Id, device.Host);
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    public async Task<CheckResult> CheckSingleDeviceAsync(Device device, CancellationToken cancellationToken)
    {
        var result = await _probeService.ProbeAsync(device, cancellationToken);
        _store.RecordCheckResult(device, result);
        _alertService.EvaluateTransition(device, result);
        return result;
    }
}
