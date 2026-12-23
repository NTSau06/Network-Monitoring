using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NetworkMonitoring.Web.Models;
using NetworkMonitoring.Web.Services;

namespace NetworkMonitoring.Web.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;
    private readonly IAuditLogService _auditLog;

    public AuthController(IAuthService authService, IAuditLogService auditLog)
    {
        _authService = authService;
        _auditLog = auditLog;
    }

    [HttpGet("me")]
    [AllowAnonymous]
    public ActionResult<AuthUserInfo> GetCurrentUser()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return Ok(new AuthUserInfo { Authenticated = false });
        }

        return Ok(new AuthUserInfo
        {
            Authenticated = true,
            Username = User.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            DisplayName = User.FindFirstValue("DisplayName") ?? User.FindFirstValue(ClaimTypes.Name) ?? string.Empty,
            Role = User.FindFirstValue(ClaimTypes.Role) ?? "Viewer"
        });
    }

    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthUserInfo>> Login([FromBody] LoginRequest request)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "-";
        var user = _authService.ValidateCredentials(request.Username, request.Password);
        if (user is null)
        {
            _auditLog.Log(request.Username ?? "unknown", "-", "LOGIN_FAILED", "Auth", "Sai tên đăng nhập hoặc mật khẩu", ip);
            return Unauthorized(new { message = "Sai tên đăng nhập hoặc mật khẩu." });
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.Name, user.Username),
            new(ClaimTypes.Role, user.Role),
            new("DisplayName", user.DisplayName)
        };

        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddHours(12) });

        _auditLog.Log(user.Username, user.Role, "LOGIN", "Auth", $"Đăng nhập thành công với quyền {user.Role}", ip);
        return Ok(user);
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout()
    {
        var username = User.FindFirstValue(ClaimTypes.Name) ?? "unknown";
        var role = User.FindFirstValue(ClaimTypes.Role) ?? "-";
        var ip = HttpContext.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "-";

        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (username != "unknown")
        {
            _auditLog.Log(username, role, "LOGOUT", "Auth", "Đăng xuất khỏi hệ thống", ip);
        }

        return Ok(new { message = "Đã đăng xuất." });
    }
}
