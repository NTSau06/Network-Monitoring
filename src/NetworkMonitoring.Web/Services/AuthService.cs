using System.Security.Cryptography;
using System.Text;
using NetworkMonitoring.Web.Models;

namespace NetworkMonitoring.Web.Services;

public interface IAuthService
{
    AuthUserInfo? ValidateCredentials(string username, string password);
}

public class AuthService : IAuthService
{
    private readonly record struct UserRecord(string Username, string DisplayName, string Role, string Salt, string PasswordHash);
    private readonly List<UserRecord> _users = new();

    public AuthService()
    {
        var adminPass = Environment.GetEnvironmentVariable("ADMIN_PASSWORD");
        if (string.IsNullOrWhiteSpace(adminPass)) adminPass = "admin123";

        var viewerPass = Environment.GetEnvironmentVariable("VIEWER_PASSWORD");
        if (string.IsNullOrWhiteSpace(viewerPass)) viewerPass = "viewer123";

        AddUser("admin", "Quản trị viên (Admin)", "Admin", adminPass);
        AddUser("viewer", "Người giám sát (Viewer)", "Viewer", viewerPass);
    }

    private void AddUser(string username, string displayName, string role, string plainPassword)
    {
        var salt = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var hash = HashPassword(plainPassword, salt);
        _users.Add(new UserRecord(username, displayName, role, salt, hash));
    }

    public AuthUserInfo? ValidateCredentials(string username, string password)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
            return null;

        var matched = _users.FirstOrDefault(u => u.Username.Equals(username.Trim(), StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrEmpty(matched.Username)) return null;

        var candidate = HashPassword(password, matched.Salt);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(candidate), Encoding.UTF8.GetBytes(matched.PasswordHash)))
            return null;

        return new AuthUserInfo
        {
            Authenticated = true,
            Username = matched.Username,
            DisplayName = matched.DisplayName,
            Role = matched.Role
        };
    }

    private static string HashPassword(string password, string salt)
    {
        var bytes = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password),
            Encoding.UTF8.GetBytes(salt),
            iterations: 50_000,
            HashAlgorithmName.SHA256,
            outputLength: 32);
        return Convert.ToBase64String(bytes);
    }
}
