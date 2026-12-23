using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Client.Infrastructure;

public sealed class LocalDatabase
{
    private readonly string _databasePath;
    private readonly DbContextOptions<ClientDbContext> _options;

    public LocalDatabase(string databasePath)
    {
        _databasePath = Path.GetFullPath(databasePath);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            ForeignKeys = true
        }.ToString();

        _options = new DbContextOptionsBuilder<ClientDbContext>()
            .UseSqlite(connectionString)
            .Options;
    }

    public ClientDbContext CreateContext() => new(_options);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);
        await using var context = CreateContext();
        await context.Database.MigrateAsync().ConfigureAwait(false);
    }
}
