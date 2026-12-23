using Client.Core;

namespace Client.Infrastructure;

public sealed class HttpApiDeviceClient : IApiDeviceClient, IDisposable
{
    private long _nextMessageId;
    private readonly HttpClient _httpClient;
    private readonly SessionContext _session;

    public HttpApiDeviceClient(HttpClient httpClient, SessionContext session)
    {
        _httpClient = httpClient;
        _session = session;
    }

    public Task<DeviceReply<AuthData>> LoginAsync(
        string login,
        string password,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply<AuthData>> ChangePasswordAsync(
        string tempToken,
        string password,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply<DeviceStateInfo>> GetDeviceStateAsync(CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> SetScheduleAsync(
        long scheduleId,
        IReadOnlyList<DeviceScheduleEntry> entries,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> FinishScheduleAsync(long scheduleId, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> StartLoadingAsync(long scheduleId, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> SetDeviceTimeAsync(
        DateTime currentTime,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> SelectLoadingCellAsync(
        long scheduleId,
        int cellId,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> CompleteLoadingAsync(
        long scheduleId,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> CancelLoadingAsync(long scheduleId, CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply<IReadOnlyList<DeviceEvent>>> GetEventsAsync(
        int limit,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    public Task<DeviceReply> AcknowledgeEventsAsync(
        IReadOnlyList<long> eventIds,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    private Task<ClientAnswer> SendAsync(
        CommandType command,
        object? data,
        string? token,
        CancellationToken cancellationToken = default) =>
        throw new NotImplementedException();

    private DeviceReply<T> ParseAnswer<T>(ClientAnswer answer) =>
        throw new NotImplementedException();

    public void Dispose() => _httpClient.Dispose();
}
