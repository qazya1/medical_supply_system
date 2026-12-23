using Microsoft.Data.Sqlite;

namespace Client.Infrastructure;

public sealed class LocalDatabase
{
    private readonly string _databasePath;

    public LocalDatabase(string databasePath)
    {
        _databasePath = databasePath;
    }

    public Task InitializeAsync() => throw new NotImplementedException();

    public SqliteConnection OpenConnection() => throw new NotImplementedException();
}
