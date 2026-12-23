namespace Client.Core;

public sealed class LoadingManager
{
    private readonly IApiDeviceClient _api;
    private readonly IScheduleStorage _scheduleStorage;
    private readonly DeviceStateManager _deviceState;

    public LoadingManager(IApiDeviceClient api, IScheduleStorage scheduleStorage, DeviceStateManager deviceState)
    {
        _api = api;
        _scheduleStorage = scheduleStorage;
        _deviceState = deviceState;
    }

    public Task<OperationResult> PrepareLoadingAsync(long scheduleId) =>
        throw new NotImplementedException();

    public Task<OperationResult> BeginLoadingAsync(long scheduleId) =>
        throw new NotImplementedException();

    public Task<OperationResult> SynchronizeTimeAsync(DateTime currentTime) =>
        throw new NotImplementedException();

    public Task<OperationResult> SelectEntryAsync(long entryId) =>
        throw new NotImplementedException();

    public Task ConfirmLoadedAsync(long entryId) =>
        throw new NotImplementedException();

    public Task<LoadingProgress> GetLoadingProgressAsync(long scheduleId) =>
        throw new NotImplementedException();

    public Task<OperationResult> CompleteLoadingAsync(long scheduleId, bool allowIncomplete) =>
        throw new NotImplementedException();

    public Task<OperationResult> CancelLoadingAsync(long scheduleId) =>
        throw new NotImplementedException();

    public Task<OperationResult> FinishScheduleAsync(long scheduleId) =>
        throw new NotImplementedException();
}
