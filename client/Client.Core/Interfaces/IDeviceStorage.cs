namespace Client.Core;

public interface IDeviceStorage
{
    Task SaveSessionAsync(Session session, int? cellCount = null);
    Task<Session?> GetSessionAsync();
    Task ClearSessionAsync();
    Task<int?> GetCellCountAsync();
    Task SaveCellCountAsync(int count);
}
