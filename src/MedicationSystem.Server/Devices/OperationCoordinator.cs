namespace MedicationSystem.Server.Devices;

public sealed class OperationCoordinator
{
    private readonly object _sync = new();
    private bool _transitioning;
    private int _activeRequests;
    private readonly HashSet<int> _busyPatients = [];

    public void BeginDayTransition() { lock (_sync) _transitioning = true; }
    public void FinishDayTransition() { lock (_sync) _transitioning = false; }
    public bool TryEnter(bool continuation = false)
    {
        lock (_sync)
        {
            if (_transitioning && !continuation) return false;
            _activeRequests++;
            return true;
        }
    }
    public bool TryEnterPatient(int patientId, bool continuation = false)
    {
        lock (_sync)
        {
            if ((_transitioning && !continuation) || !_busyPatients.Add(patientId)) return false;
            _activeRequests++;
            return true;
        }
    }
    public void Exit() { lock (_sync) _activeRequests = Math.Max(0, _activeRequests - 1); }
    public void ExitPatient(int patientId) { lock (_sync) { _busyPatients.Remove(patientId); _activeRequests = Math.Max(0, _activeRequests - 1); } }
    public bool HasActiveRequests { get { lock (_sync) return _activeRequests > 0; } }
    public bool IsTransitioning { get { lock (_sync) return _transitioning; } }
}
