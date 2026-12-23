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

    public async Task<AuthResult> RestoreSessionAsync()
    {
        var savedSession = await _deviceStorage.GetSessionAsync();
        if (savedSession is null || savedSession.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            _session.Clear();
            if (savedSession is not null)
            {
                await _deviceStorage.ClearSessionAsync();
            }

            return new AuthResult(CommandAnswerCode.InvalidToken, null, false);
        }

        var cellCount = await _deviceStorage.GetCellCountAsync();
        _session.Set(savedSession);
        return new AuthResult(CommandAnswerCode.Success, cellCount, false);
    }

    public Task InvalidateSessionAsync() =>
        throw new NotImplementedException();

    public Task LogoutAsync() =>
        throw new NotImplementedException();
}
