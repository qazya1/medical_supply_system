using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using MedicationSystem.Server.Domain;
using MedicationSystem.Shared;
using Microsoft.IdentityModel.Tokens;

namespace MedicationSystem.Server.Managers;

public sealed class AuthenticationManager(UsersRepository users, string signingKey, IConfiguration configuration)
{
    public async Task<AuthData?> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var user = await users.FindByPhoneAsync(UserCredentials.NormalizePhone(request.Phone), ct);
        if (user is null || !VerifyPassword(user, request.Password)) return null;
        var role = GetRole(user);
        var pair = IssuePair(user, role);
        user.RefreshTokenHash = HashToken(pair.RefreshToken);
        user.RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(GetRefreshLifetimeDays());
        await users.SaveChangesAsync(ct);
        return new AuthData(user.Id, $"{user.FirstName} {user.LastName}", role, pair.AccessToken, pair.RefreshToken);
    }

    public async Task<AuthData?> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        var user = await users.FindByIdAsync(request.UserId, ct);
        if (user?.RefreshTokenHash is null || user.RefreshTokenExpiresAt <= DateTimeOffset.UtcNow ||
            !FixedHashEquals(user.RefreshTokenHash, HashToken(request.RefreshToken))) return null;
        var role = GetRole(user);
        var pair = IssuePair(user, role);
        user.RefreshTokenHash = HashToken(pair.RefreshToken);
        user.RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddDays(GetRefreshLifetimeDays());
        await users.SaveChangesAsync(ct);
        return new AuthData(user.Id, $"{user.FirstName} {user.LastName}", role, pair.AccessToken, pair.RefreshToken);
    }

    private (string AccessToken, string RefreshToken) IssuePair(User user, UserRole role)
    {
        var minutes = double.TryParse(configuration["Jwt:AccessMinutes"], out var m) ? m : 15;
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Role, role.ToString()),
            new Claim(ClaimTypes.Name, $"{user.FirstName} {user.LastName}")
        };
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
            SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken("MedicationSystem", "MedicationSystem.Client", claims,
            expires: DateTime.UtcNow.AddMinutes(minutes), signingCredentials: credentials);
        return (new JwtSecurityTokenHandler().WriteToken(jwt), Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
    }

    private double GetRefreshLifetimeDays() =>
        double.TryParse(configuration["Jwt:RefreshDays"], out var days) ? days : 7;

    private static UserRole GetRole(User user) => user switch
    {
        Doctor => UserRole.Doctor,
        Nurse => UserRole.Nurse,
        _ => UserRole.Patient
    };

    private static string HashToken(string token) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static bool FixedHashEquals(string storedHash, string candidateHash) =>
        CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(storedHash), Convert.FromBase64String(candidateHash));

    private static bool VerifyPassword(User user, string password)
    {
        try
        {
            var salt = Convert.FromBase64String(user.Salt);
            var expected = Convert.FromBase64String(user.PasswordHash);
            return CryptographicOperations.FixedTimeEquals(expected,
                Rfc2898DeriveBytes.Pbkdf2(password, salt, 210_000, HashAlgorithmName.SHA256, expected.Length));
        }
        catch { return false; }
    }
}
