using System.Text.Json;
using Microsoft.Extensions.Options;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public class SettingsService : ISettingsService
{
    private readonly object _sync = new();
    private readonly string _settingsFile;
    private readonly ILogger<SettingsService> _logger;
    private readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private RuntimeSettings _current;

    public SettingsService(IOptions<MonitoringOptions> options, IHostEnvironment env, ILogger<SettingsService> logger)
    {
        _logger = logger;
        var opt = options.Value;
        var dataDir = Path.IsPathRooted(opt.DataDirectory)
            ? opt.DataDirectory
            : Path.Combine(env.ContentRootPath, opt.DataDirectory);

        Directory.CreateDirectory(dataDir);
        _settingsFile = Path.Combine(dataDir, "settings.json");

        _current = new RuntimeSettings
        {
            CheckIntervalSeconds = Math.Clamp(opt.CheckIntervalSeconds, 3, 300),
            DefaultTimeoutMs = Math.Clamp(opt.DefaultTimeoutMs, 500, 15000),
            WebhookEnabled = false,
            WebhookUrl = string.Empty,
            TelegramEnabled = false,
            TelegramBotToken = string.Empty,
            TelegramChatId = string.Empty,
            NotifyOnWarning = true,
            NotifyOnRecovery = true
        };

        LoadFromDisk();
    }

    private void LoadFromDisk()
    {
        if (!File.Exists(_settingsFile)) return;
        try
        {
            var json = File.ReadAllText(_settingsFile);
            var loaded = JsonSerializer.Deserialize<RuntimeSettings>(json, _jsonOptions);
            if (loaded is not null)
            {
                _current = Normalize(loaded);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not load settings.json; using defaults.");
        }
    }

    public RuntimeSettings GetSettings()
    {
        lock (_sync)
        {
            return new RuntimeSettings
            {
                CheckIntervalSeconds = _current.CheckIntervalSeconds,
                DefaultTimeoutMs = _current.DefaultTimeoutMs,
                WebhookEnabled = _current.WebhookEnabled,
                WebhookUrl = _current.WebhookUrl,
                TelegramEnabled = _current.TelegramEnabled,
                TelegramBotToken = _current.TelegramBotToken,
                TelegramChatId = _current.TelegramChatId,
                NotifyOnWarning = _current.NotifyOnWarning,
                NotifyOnRecovery = _current.NotifyOnRecovery
            };
        }
    }

    public RuntimeSettings UpdateSettings(RuntimeSettings updated)
    {
        lock (_sync)
        {
            _current = Normalize(updated);
            try
            {
                File.WriteAllText(_settingsFile, JsonSerializer.Serialize(_current, _jsonOptions));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to persist settings.json");
            }
            return GetSettings();
        }
    }

    private static RuntimeSettings Normalize(RuntimeSettings s) => new()
    {
        CheckIntervalSeconds = Math.Clamp(s.CheckIntervalSeconds, 3, 300),
        DefaultTimeoutMs = Math.Clamp(s.DefaultTimeoutMs, 500, 15000),
        WebhookEnabled = s.WebhookEnabled,
        WebhookUrl = (s.WebhookUrl ?? string.Empty).Trim(),
        TelegramEnabled = s.TelegramEnabled,
        TelegramBotToken = (s.TelegramBotToken ?? string.Empty).Trim(),
        TelegramChatId = (s.TelegramChatId ?? string.Empty).Trim(),
        NotifyOnWarning = s.NotifyOnWarning,
        NotifyOnRecovery = s.NotifyOnRecovery
    };
}
