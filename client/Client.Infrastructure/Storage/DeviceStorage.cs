using Client.Core;

namespace Client.Infrastructure;

public sealed class DeviceStorage : IDeviceStorage
{
    private readonly LocalDatabase _database;

    public DeviceStorage(LocalDatabase database)
    {
        _database = database;
    }

    public Task SaveSessionAsync(Session session) =>
        throw new NotImplementedException();

    public Task<Session?> GetSessionAsync() =>
        throw new NotImplementedException();

    public Task ClearSessionAsync() =>
        throw new NotImplementedException();

    public Task<int?> GetCellCountAsync() =>
        throw new NotImplementedException();

    public Task SaveCellCountAsync(int count) =>
        throw new NotImplementedException();

    private byte[] ProtectToken(string token) => throw new NotImplementedException();

    private string UnprotectToken(byte[] data) => throw new NotImplementedException();
}
