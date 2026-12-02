namespace MedicationSystem.DeviceSimulator.Simulation;

public enum FaultMode { None, RejectNext, DropNextCallback, TimeoutNextCommand }
public sealed record FaultRequest(FaultMode Mode, int DelayMilliseconds = 0);

/// <summary>One-shot fault injection used only by the Development simulator UI.</summary>
public sealed class FaultController
{
    private readonly object _gate = new();
    private FaultRequest _next = new(FaultMode.None);

    public void Configure(FaultRequest request)
    {
        if (request.DelayMilliseconds is < 0 or > 30_000) throw new ArgumentOutOfRangeException(nameof(request));
        lock (_gate) _next = request;
    }

    public FaultRequest TakeNext()
    {
        lock (_gate)
        {
            var next = _next;
            _next = new(FaultMode.None);
            return next;
        }
    }
}
