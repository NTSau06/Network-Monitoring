using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class MonitoringBackgroundService : BackgroundService
{
    private readonly IDataStore _store;
    private readonly INetworkProbeService _probeService;
    private readonly AlertService _alertService;
    private readonly ISettingsService _settingsService;
    private readonly IRealtimeBroadcaster _broadcaster;
    private readonly ILogger<MonitoringBackgroundService> _logger;

    public MonitoringBackgroundService(
        IDataStore store,
        INetworkProbeService probeService,
        AlertService alertService,
        ISettingsService settingsService,
        IRealtimeBroadcaster broadcaster,
        ILogger<MonitoringBackgroundService> logger)
    {
        _store = store;
        _probeService = probeService;
        _alertService = alertService;
        _settingsService = settingsService;
        _broadcaster = broadcaster;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Network Monitoring Worker started (SignalR Real-Time enabled).");

        await RunMonitoringSweepAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            var intervalSec = Math.Clamp(_settingsService.GetSettings().CheckIntervalSeconds, 3, 300);
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSec), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            await RunMonitoringSweepAsync(stoppingToken);
        }
    }

    public async Task RunMonitoringSweepAsync(CancellationToken cancellationToken)
    {
        var devices = _store.GetDevices().Where(d => d.Enabled).ToList();
        if (devices.Count == 0)
        {
            await _broadcaster.BroadcastSummaryAsync(cancellationToken);
            return;
        }

        using var semaphore = new SemaphoreSlim(10);
        var tasks = devices.Select(async device =>
        {
            await semaphore.WaitAsync(cancellationToken);
            try
            {
                await CheckSingleDeviceInternalAsync(device, cancellationToken);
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
        await _broadcaster.BroadcastSummaryAsync(cancellationToken);
    }

    public async Task<CheckResult> CheckSingleDeviceAsync(Device device, CancellationToken cancellationToken)
    {
        var result = await CheckSingleDeviceInternalAsync(device, cancellationToken);
        await _broadcaster.BroadcastSummaryAsync(cancellationToken);
        return result;
    }

    private async Task<CheckResult> CheckSingleDeviceInternalAsync(Device device, CancellationToken cancellationToken)
    {
        var result = await _probeService.ProbeAsync(device, cancellationToken);
        _store.RecordCheckResult(device, result);
        _alertService.EvaluateTransition(device, result);
        return result;
    }
}
