using System.Diagnostics;

namespace Client.Core;

public sealed class DeviceStateManager
{
    private readonly IApiDeviceClient _api;
    private int _stale;

    public DeviceStateManager(IApiDeviceClient api)
    {
        _api = api;
    }

    public DeviceStateInfo? Snapshot { get; private set; }
    public bool IsStale => Volatile.Read(ref _stale) != 0;
    public event EventHandler? StateChanged;

    public Task<DeviceReply<DeviceStateInfo>> RefreshAsync() =>
        throw new NotImplementedException();

    public void MarkStale()
    {
        if (Interlocked.Exchange(ref _stale, 1) != 0 || StateChanged is not { } handlers)
        {
            return;
        }

        foreach (EventHandler handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, EventArgs.Empty);
            }
            catch (Exception failure)
            {
                Trace.TraceWarning("Device state observer failed ({0}).", failure.GetType().Name);
            }
        }
    }
}
