using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface IDataStore
{
    IReadOnlyList<Device> GetDevices();
    Device? GetDevice(string id);
    Device AddDevice(Device device);
    Device? UpdateDevice(string id, CreateDeviceRequest request);
    Device? SetDeviceEnabled(string id, bool enabled);
    bool DeleteDevice(string id);
    void RecordCheckResult(Device device, CheckResult result);
    IReadOnlyList<CheckResult> GetDeviceHistory(string deviceId, int limit = 60);
    IReadOnlyList<AlertEvent> GetAlerts(bool unacknowledgedOnly = false, int limit = 50);
    AlertEvent AddAlert(AlertEvent alert);
    bool AcknowledgeAlert(string alertId);
    int AcknowledgeAllAlerts();
}
