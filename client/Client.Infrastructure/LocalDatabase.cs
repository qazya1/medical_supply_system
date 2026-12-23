namespace Client.Infrastructure;
public sealed class LocalDatabase(string databasePath)
{
    private readonly string _databasePath = databasePath;
    public Task InitializeAsync() => throw new NotImplementedException();
    public Microsoft.Data.Sqlite.SqliteConnection OpenConnection() => throw new NotImplementedException();
}
