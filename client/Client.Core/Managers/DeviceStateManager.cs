using System.Diagnostics;

namespace Client.Core;

public sealed class DeviceStateManager
{
    private readonly IApiDeviceClient _api;
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly object _sync = new();
    private DeviceStateInfo? _snapshot;
    private bool _isStale;
    private long _generation;

    public DeviceStateManager(IApiDeviceClient api)
    {
        _api = api;
    }

    public DeviceStateInfo? Snapshot
    {
        get { lock (_sync) { return _snapshot; } }
    }

    public bool IsStale
    {
        get { lock (_sync) { return _isStale; } }
    }

    public event EventHandler? StateChanged;

    public async Task<DeviceReply<DeviceStateInfo>> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long started;
            lock (_sync)
            {
                started = _generation;
            }

            var reply = await _api.GetDeviceStateAsync(cancellationToken).ConfigureAwait(false);
            if (reply.Code != CommandAnswerCode.Success || reply.Data is null)
            {
                MarkStale();
                return reply;
            }

            lock (_sync)
            {
                _snapshot = reply.Data;
                _isStale = _generation != started;
            }

            Notify();
            return reply;
        }
        catch
        {
            MarkStale();
            throw;
        }
        finally
        {
            _refresh.Release();
        }
    }

    public void MarkStale()
    {
        bool changed;
        lock (_sync)
        {
            _generation++;
            changed = !_isStale;
            _isStale = true;
        }

        if (changed)
        {
            Notify();
        }
    }

    private void Notify()
    {
        if (StateChanged is not { } handlers)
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
