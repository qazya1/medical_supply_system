namespace Client.Core;

public sealed class AuthenticationManager
{
    private string? _temporaryToken;
    private readonly IApiDeviceClient _api;
    private readonly IDeviceStorage _deviceStorage;
    private readonly SessionContext _session;

    public AuthenticationManager(IApiDeviceClient api, IDeviceStorage deviceStorage, SessionContext session)
    {
        _api = api;
        _deviceStorage = deviceStorage;
        _session = session;
    }

    public Task<AuthResult> LoginAsync(string login, string password) =>
        throw new NotImplementedException();

    public Task<AuthResult> ChangePasswordAsync(string password) =>
        throw new NotImplementedException();

    public Task<AuthResult> RestoreSessionAsync() =>
        throw new NotImplementedException();

    public Task InvalidateSessionAsync() =>
        throw new NotImplementedException();

    public Task LogoutAsync() =>
        throw new NotImplementedException();
}
