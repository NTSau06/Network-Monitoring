using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.Cookies;
using NetworkMonitoring.Web.Hubs;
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

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "NetPulse.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.Events.OnRedirectToLogin = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return ctx.Response.WriteAsJsonAsync(new { message = "Vui lòng đăng nhập để sử dụng tính năng này." });
        };
        options.Events.OnRedirectToAccessDenied = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return ctx.Response.WriteAsJsonAsync(new { message = "Tài khoản Viewer không có quyền thực hiện thao tác này (yêu cầu quyền Admin)." });
        };
    });

builder.Services.AddAuthorization();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddHttpClient("NetworkProbe", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("NetPulseMonitor/4.0");
});

builder.Services.AddSingleton<IAuthService, AuthService>();
builder.Services.AddSingleton<IAuditLogService, AuditLogService>();
builder.Services.AddSingleton<ISettingsService, SettingsService>();
builder.Services.AddSingleton<IDataStore, JsonDataStore>();
builder.Services.AddSingleton<INetworkProbeService, NetworkProbeService>();
builder.Services.AddSingleton<INetworkInterfaceService, NetworkInterfaceService>();
builder.Services.AddSingleton<ILanDiscoveryService, LanDiscoveryService>();
builder.Services.AddSingleton<INetworkToolsService, NetworkToolsService>();
builder.Services.AddSingleton<AlertService>();
builder.Services.AddSingleton<IRemoteAgentStore, RemoteAgentStore>();
builder.Services.AddSingleton<IRealtimeBroadcaster, RealtimeBroadcaster>();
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

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<MonitoringHub>("/hubs/monitoring").RequireAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "Healthy", version = "4.0", timestampUtc = DateTime.UtcNow }));
app.MapGet("/status", (IWebHostEnvironment env) => Results.File(Path.Combine(env.WebRootPath, "status.html"), "text/html; charset=utf-8"));
app.MapGet("/report", (IWebHostEnvironment env) => Results.File(Path.Combine(env.WebRootPath, "report.html"), "text/html; charset=utf-8"));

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
    Console.WriteLine("  NetPulse NOC v4.0 (SignalR + RBAC + Audit + Telegram)");
    Console.WriteLine($"  NOC Dashboard   : http://localhost:{port}");
    Console.WriteLine($"  Public Status   : http://localhost:{port}/status");
    if (!string.IsNullOrWhiteSpace(lanIp))
    {
        Console.WriteLine($"  Mang LAN        : http://{lanIp}:{port}");
    }
    Console.WriteLine("  Tai khoan mau   : admin/admin123 | viewer/viewer123");
    Console.WriteLine("============================================================");
});

app.Run();
