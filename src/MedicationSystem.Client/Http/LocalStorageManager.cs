using MedicationSystem.Shared;

namespace MedicationSystem.Client.Http;

/// <summary>Encapsulates per-browser authentication state held in ASP.NET's server-side session.</summary>
public sealed class LocalStorageManager(IHttpContextAccessor contextAccessor)
{
    private ISession Session => contextAccessor.HttpContext?.Session
        ?? throw new InvalidOperationException("Session middleware is not available for this request.");

    public bool IsAuthenticated => Session.GetString("token") is not null;
    public string? UserName => Session.GetString("name");
    public string? Role => Session.GetString("role");

    public void StoreAuthentication(AuthData auth)
    {
        Session.SetString("token", auth.AccessToken);
        Session.SetString("refresh", auth.RefreshToken);
        Session.SetInt32("userId", auth.UserId);
        Session.SetString("name", auth.Name);
        Session.SetString("role", auth.Role.ToString());
    }

    public void Clear() => Session.Clear();
}
