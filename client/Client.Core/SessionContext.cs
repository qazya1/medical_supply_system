namespace Client.Core;

public sealed class SessionContext
{
    private Session? _current;

    public Session? Current => Volatile.Read(ref _current);
    public event EventHandler? SessionChanged;

    public void Set(Session session)
    {
        Volatile.Write(ref _current, session);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        Volatile.Write(ref _current, null);
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }
}
