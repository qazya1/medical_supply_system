namespace Client.Core;

public sealed class SessionContext
{
    public Session? Current { get; private set; }
    public event EventHandler? SessionChanged;

    public void Set(Session session)
    {
        Current = session;
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        Current = null;
        SessionChanged?.Invoke(this, EventArgs.Empty);
    }
}
