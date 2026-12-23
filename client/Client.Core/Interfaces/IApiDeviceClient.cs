namespace Client.Core;

public interface IApiDeviceClient
{
    Task<DeviceReply<AuthData>> LoginAsync(
        string login,
        string password,
        CancellationToken cancellationToken = default);
    Task<DeviceReply<AuthData>> ChangePasswordAsync(
        string tempToken,
        string password,
        CancellationToken cancellationToken = default);
    Task<DeviceReply<DeviceStateInfo>> GetDeviceStateAsync(CancellationToken cancellationToken = default);
    Task<DeviceReply> SetScheduleAsync(
        long scheduleId,
        IReadOnlyList<DeviceScheduleEntry> entries,
        CancellationToken cancellationToken = default);
    Task<DeviceReply> FinishScheduleAsync(long scheduleId, CancellationToken cancellationToken = default);
    Task<DeviceReply> StartLoadingAsync(long scheduleId, CancellationToken cancellationToken = default);
    Task<DeviceReply> SetDeviceTimeAsync(DateTime currentTime, CancellationToken cancellationToken = default);
    Task<DeviceReply> SelectLoadingCellAsync(
        long scheduleId,
        int cellId,
        CancellationToken cancellationToken = default);
    Task<DeviceReply> CompleteLoadingAsync(long scheduleId, CancellationToken cancellationToken = default);
    Task<DeviceReply> CancelLoadingAsync(long scheduleId, CancellationToken cancellationToken = default);
    Task<DeviceReply<IReadOnlyList<DeviceEvent>>> GetEventsAsync(
        int limit,
        CancellationToken cancellationToken = default);
    Task<DeviceReply> AcknowledgeEventsAsync(
        IReadOnlyList<long> eventIds,
        CancellationToken cancellationToken = default);
}
