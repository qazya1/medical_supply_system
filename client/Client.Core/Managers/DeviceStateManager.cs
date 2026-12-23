namespace Client.Core;

public sealed class DeviceStateManager
{
    private readonly IApiDeviceClient _api;

    public DeviceStateManager(IApiDeviceClient api)
    {
        _api = api;
    }

    public DeviceStateInfo? Snapshot { get; private set; }
    public bool IsStale { get; private set; }
    public event EventHandler? StateChanged;

    public Task<DeviceReply<DeviceStateInfo>> RefreshAsync() =>
        throw new NotImplementedException();

    public void MarkStale() => IsStale = true;
}
