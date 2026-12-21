using System.Text.Json.Serialization;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

var builder = WebApplication.CreateBuilder(args);

var envPort = Environment.GetEnvironmentVariable("PORT");
if (!string.IsNullOrWhiteSpace(envPort))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{envPort}");
}

builder.Services.Configure<MonitoringOptions>(
    builder.Configuration.GetSection(MonitoringOptions.SectionName));

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddHttpClient("NetworkProbe", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("NetPulseMonitor/2.0");
});

builder.Services.AddSingleton<ISettingsService, SettingsService>();
builder.Services.AddSingleton<IDataStore, JsonDataStore>();
builder.Services.AddSingleton<INetworkProbeService, NetworkProbeService>();
builder.Services.AddSingleton<INetworkInterfaceService, NetworkInterfaceService>();
builder.Services.AddSingleton<ILanDiscoveryService, LanDiscoveryService>();
builder.Services.AddSingleton<INetworkToolsService, NetworkToolsService>();
builder.Services.AddSingleton<AlertService>();
builder.Services.AddSingleton<IRemoteAgentStore, RemoteAgentStore>();
builder.Services.AddSingleton<MonitoringBackgroundService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<MonitoringBackgroundService>());

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers["Cache-Control"] = "no-cache, must-revalidate";
    }
});

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "Healthy", version = "3.0", timestampUtc = DateTime.UtcNow }));

app.Lifetime.ApplicationStarted.Register(() =>
{
    var port = Environment.GetEnvironmentVariable("PORT") ?? "5080";
    var lanIp = System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up
                 && n.NetworkInterfaceType is not System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                                          and not System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Select(u => u.Address)
        .FirstOrDefault(a => a.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
                          && !a.ToString().StartsWith("169.254."))
        ?.ToString();

    Console.WriteLine("============================================================");
    Console.WriteLine("  NetPulse Network Monitoring v3.0 dang chay!");
    Console.WriteLine($"  Dashboard (May nay) : http://localhost:{port}");
    if (!string.IsNullOrWhiteSpace(lanIp))
    {
        Console.WriteLine($"  Dashboard (Mang LAN): http://{lanIp}:{port}");
    }
    Console.WriteLine("============================================================");
});

app.Run();
