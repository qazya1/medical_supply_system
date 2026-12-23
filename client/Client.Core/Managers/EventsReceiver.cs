using System.Diagnostics;

namespace Client.Core;

public sealed class EventsReceiver
{
    private const int BatchLimit = 100;
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    private readonly IApiDeviceClient _api;
    private readonly IEventStorage _eventStorage;
    private readonly AuthenticationManager _auth;
    private readonly DeviceStateManager _deviceState;
    private readonly SessionContext _session;
    private long _intervalTicks;
    private int _running;

    public EventsReceiver(
        IApiDeviceClient api,
        IEventStorage eventStorage,
        AuthenticationManager auth,
        DeviceStateManager deviceState,
        SessionContext session,
        TimeSpan interval)
    {
        _api = api;
        _eventStorage = eventStorage;
        _auth = auth;
        _deviceState = deviceState;
        _session = session;
        SetInterval(interval);
    }

    public event EventHandler<IReadOnlyList<DeviceEvent>>? EventsReceived;
    public event EventHandler<bool>? SynchronizationStatusChanged;

    public async Task RunAsync(CancellationToken ct)
    {
        var session = _session.Current;
        if (session is null || ct.IsCancellationRequested)
        {
            return;
        }

        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException("Event polling is already running.");
        }

        bool? lastStatus = null;
        try
        {
            while (IsCurrent(session, ct))
            {
                CommandAnswerCode result;
                try
                {
                    result = await PollOnceAsync(session, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception failure)
                {
                    Trace.TraceWarning("Event synchronization failed ({0}).", failure.GetType().Name);
                    result = CommandAnswerCode.Error;
                }

                if (!IsCurrent(session, ct))
                {
                    break;
                }

                if (result == CommandAnswerCode.InvalidToken)
                {
                    try
                    {
                        await _auth.InvalidateSessionAsync(session).ConfigureAwait(false);
                    }
                    catch (Exception failure)
                    {
                        Trace.TraceError("Could not clear the rejected session ({0}).", failure.GetType().Name);
                    }

                    break;
                }

                var success = result == CommandAnswerCode.Success;
                if (lastStatus != success)
                {
                    lastStatus = success;
                    Publish(SynchronizationStatusChanged, success);
                }

                var delay = success ? TimeSpan.FromTicks(Interlocked.Read(ref _intervalTicks)) : RetryInterval;
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    public void SetInterval(TimeSpan value)
    {
        if (value <= TimeSpan.Zero || value.TotalMilliseconds > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }

        Interlocked.Exchange(ref _intervalTicks, value.Ticks);
    }

    private async Task<CommandAnswerCode> PollOnceAsync(Session session, CancellationToken ct)
    {
        var reply = await _api.GetEventsAsync(BatchLimit, ct).ConfigureAwait(false);
        if (!IsCurrent(session, ct) || reply.Code != CommandAnswerCode.Success)
        {
            return reply.Code;
        }

        var batch = reply.Data ?? throw new InvalidDataException("Successful GET_EVENTS has no event batch.");
        if (batch.Count == 0)
        {
            return CommandAnswerCode.Success;
        }

        var added = await _eventStorage.SaveEventsAsync(batch).ConfigureAwait(false);
        if (!IsCurrent(session, ct))
        {
            return CommandAnswerCode.Success;
        }

        if (added.Count != 0)
        {
            Publish(EventsReceived, added);
        }

        _deviceState.MarkStale();

        if (!IsCurrent(session, ct))
        {
            return CommandAnswerCode.Success;
        }

        var response = await _api.AcknowledgeEventsAsync(
            batch.Select(item => item.EventId).Distinct().ToArray(), ct).ConfigureAwait(false);
        return response.Code;
    }

    private bool IsCurrent(Session session, CancellationToken ct) =>
        !ct.IsCancellationRequested && ReferenceEquals(session, _session.Current);

    private void Publish<T>(EventHandler<T>? handlers, T value)
    {
        if (handlers is null)
        {
            return;
        }

        foreach (EventHandler<T> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(this, value);
            }
            catch (Exception failure)
            {
                Trace.TraceWarning("Event observer failed ({0}).", failure.GetType().Name);
            }
        }
    }
}
