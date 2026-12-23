using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Client.Core;
using Microsoft.EntityFrameworkCore;

namespace Client.Infrastructure;

public sealed class DeviceStorage : IDeviceStorage
{
    private const int SettingsId = 1;

    private readonly LocalDatabase _database;
    private readonly Func<string, byte[]> _protectToken;
    private readonly Func<byte[], string> _unprotectToken;

    [SupportedOSPlatform("windows")]
    public DeviceStorage(LocalDatabase database)
        : this(database, ProtectToken, UnprotectToken)
    {
    }

    public DeviceStorage(
        LocalDatabase database,
        Func<string, byte[]> protectToken,
        Func<byte[], string> unprotectToken)
    {
        _database = database;
        _protectToken = protectToken;
        _unprotectToken = unprotectToken;
    }

    public async Task SaveSessionAsync(Session session, int? cellCount = null)
    {
        if (cellCount is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cellCount));
        }

        var protectedToken = _protectToken(session.Token);
        await using var context = _database.CreateContext();
        var settings = await GetOrAddSettingsAsync(context).ConfigureAwait(false);
        if (cellCount is not null)
        {
            settings.CellCount = cellCount;
        }

        var entity = settings.Session ??= new SessionEntity { SettingsId = SettingsId };
        entity.Login = session.Login;
        entity.ProtectedToken = protectedToken;
        entity.ExpiresAt = session.ExpiresAt;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    public async Task<Session?> GetSessionAsync()
    {
        await using var context = _database.CreateContext();
        var entity = await context.Set<SessionEntity>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.SettingsId == SettingsId).ConfigureAwait(false);

        if (entity is null)
        {
            return null;
        }

        string token;
        try
        {
            token = _unprotectToken(entity.ProtectedToken);
        }
        catch (CryptographicException)
        {
            // A new login can replace the unreadable token without removing other local data.
            return null;
        }

        return new Session(entity.Login, token, entity.ExpiresAt);
    }

    public async Task ClearSessionAsync()
    {
        await using var context = _database.CreateContext();
        await context.Set<SessionEntity>().Where(x => x.SettingsId == SettingsId)
            .ExecuteDeleteAsync().ConfigureAwait(false);
    }

    public async Task<int?> GetCellCountAsync()
    {
        await using var context = _database.CreateContext();
        return await context.Set<DeviceSettingsEntity>().Where(x => x.Id == SettingsId)
            .Select(x => x.CellCount).SingleOrDefaultAsync().ConfigureAwait(false);
    }

    public async Task SaveCellCountAsync(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await using var context = _database.CreateContext();
        var settings = await GetOrAddSettingsAsync(context).ConfigureAwait(false);
        settings.CellCount = count;
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    private static async Task<DeviceSettingsEntity> GetOrAddSettingsAsync(ClientDbContext context)
    {
        var settings = await context.Set<DeviceSettingsEntity>().Include(x => x.Session)
            .SingleOrDefaultAsync(x => x.Id == SettingsId).ConfigureAwait(false);
        if (settings is null)
        {
            settings = new DeviceSettingsEntity { Id = SettingsId };
            context.Add(settings);
        }

        return settings;
    }

    [SupportedOSPlatform("windows")]
    private static byte[] ProtectToken(string token) =>
        ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser);

    [SupportedOSPlatform("windows")]
    private static string UnprotectToken(byte[] data) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser));
}
