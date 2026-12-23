namespace Client.Core;

public interface IDeviceStorage
{
    Task SaveSessionAsync(Session session);
    Task<Session?> GetSessionAsync();
    Task ClearSessionAsync();
    Task<int?> GetCellCountAsync();
    Task SaveCellCountAsync(int count);
}
