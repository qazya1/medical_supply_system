namespace Client.Core;

public sealed class AuthenticationManager
{
    private readonly IApiDeviceClient _api;
    private readonly IDeviceStorage _deviceStorage;
    private readonly SessionContext _session;
    private string? _temporaryToken;
    private string? _temporaryLogin;

    public AuthenticationManager(IApiDeviceClient api, IDeviceStorage deviceStorage, SessionContext session)
    {
        _api = api;
        _deviceStorage = deviceStorage;
        _session = session;
    }

    public async Task<AuthResult> LoginAsync(
        string login, string password, CancellationToken cancellationToken = default)
    {
        CancelPasswordChange();
        var reply = await _api.LoginAsync(login, password, cancellationToken);
        if (reply.Code == CommandAnswerCode.Success)
        {
            return await SaveSessionAsync(login, reply.Data);
        }

        if (reply.Code == CommandAnswerCode.PasswordChangeRequired)
        {
            if (reply.Data is not { Token: { Length: > 0 } token, ExpiresAt: null, CellCount: null })
            {
                throw new InvalidDataException("Invalid temporary session data.");
            }

            _temporaryToken = token;
            _temporaryLogin = login;
            return new AuthResult(reply.Code, null, true);
        }

        return new AuthResult(reply.Code, null, false);
    }

    public async Task<AuthResult> ChangePasswordAsync(
        string password, CancellationToken cancellationToken = default)
    {
        var token = _temporaryToken;
        var login = _temporaryLogin;
        if (token is null || login is null)
        {
            return new AuthResult(CommandAnswerCode.InvalidToken, null, false);
        }

        var reply = await _api.ChangePasswordAsync(token, password, cancellationToken);
        if (reply.Code is CommandAnswerCode.Success or CommandAnswerCode.InvalidToken)
        {
            CancelPasswordChange();
        }

        if (reply.Code == CommandAnswerCode.Success)
        {
            return await SaveSessionAsync(login, reply.Data);
        }

        return new AuthResult(reply.Code, null, false);
    }

    private async Task<AuthResult> SaveSessionAsync(string login, AuthData? data)
    {
        if (data is not { Token: { Length: > 0 } token, ExpiresAt: { } expiration, CellCount: > 0 }
            || expiration <= DateTimeOffset.UtcNow)
        {
            throw new InvalidDataException("Invalid ordinary session data.");
        }

        var session = new Session(login, token, expiration);
        await _deviceStorage.SaveSessionAsync(session, data.CellCount);
        _session.Set(session);
        return new AuthResult(CommandAnswerCode.Success, data.CellCount, false);
    }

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

    public void CancelPasswordChange()
    {
        _temporaryToken = null;
        _temporaryLogin = null;
    }

    public async Task InvalidateSessionAsync()
    {
        CancelPasswordChange();
        await _deviceStorage.ClearSessionAsync();
        _session.Clear();
    }

    public Task LogoutAsync() => InvalidateSessionAsync();
}
