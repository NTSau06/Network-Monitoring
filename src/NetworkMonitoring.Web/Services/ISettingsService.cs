using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface ISettingsService
{
    RuntimeSettings GetSettings();
    RuntimeSettings UpdateSettings(RuntimeSettings updated);
}
