namespace Client.Core;

public sealed class EventsReceiver
{
    private readonly IApiDeviceClient _api;
    private readonly IEventStorage _eventStorage;
    private readonly AuthenticationManager _auth;
    private readonly DeviceStateManager _deviceState;
    private TimeSpan _interval;

    public EventsReceiver(
        IApiDeviceClient api,
        IEventStorage eventStorage,
        AuthenticationManager auth,
        DeviceStateManager deviceState,
        TimeSpan interval)
    {
        _api = api;
        _eventStorage = eventStorage;
        _auth = auth;
        _deviceState = deviceState;
        _interval = interval;
    }

    public event EventHandler<IReadOnlyList<DeviceEvent>>? EventsReceived;

    public Task RunAsync(CancellationToken ct) =>
        throw new NotImplementedException();

    public void SetInterval(TimeSpan value) =>
        throw new NotImplementedException();

    private Task PollOnceAsync(CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
