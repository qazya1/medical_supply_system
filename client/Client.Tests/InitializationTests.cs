using System.Text;
using Client.Core;
using Client.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Client.Tests;

public sealed class InitializationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("medsys-test-");

    private LocalDatabase OpenDatabase() => new(Path.Combine(_directory.FullName, "client.db"));

    [Fact]
    public async Task InitialMigrationCreatesNineTablesAndPreservesDataOnReopen()
    {
        var database = OpenDatabase();
        await database.InitializeAsync();

        await using (var context = database.CreateContext())
        {
            var migrations = await context.Database.GetAppliedMigrationsAsync();
            Assert.Collection(migrations,
                initial => Assert.EndsWith("_InitialCreate", initial),
                pending => Assert.EndsWith("_PendingScheduleInstallation", pending));
            await context.Database.OpenConnectionAsync();
            await using var command = context.Database.GetDbConnection().CreateCommand();
            command.CommandText = """
                SELECT name FROM sqlite_schema WHERE type = 'table'
                AND name NOT IN ('sqlite_sequence', '__EFMigrationsHistory', '__EFMigrationsLock')
                ORDER BY name
                """;
            await using var reader = await command.ExecuteReaderAsync();
            var tables = new List<string>();
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }

            Assert.Equal(
                ["DeviceEvents", "DeviceSettings", "ScheduleDoses", "ScheduleEntries",
                 "ScheduleTemplates", "Schedules", "Session", "TemplateDoses", "TemplateEntries"],
                tables);
        }

        await TestStorage(database).SaveCellCountAsync(7);
        var reopened = OpenDatabase();
        await reopened.InitializeAsync();
        Assert.Equal(7, await TestStorage(reopened).GetCellCountAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartupRestoresOnlyUnexpiredSession(bool isCurrent)
    {
        var database = OpenDatabase();
        await database.InitializeAsync();
        var storage = TestStorage(database);
        var session = new Session("operator", "test-token",
            DateTimeOffset.UtcNow.AddDays(isCurrent ? 1 : -1));
        await storage.SaveSessionAsync(session);
        await storage.SaveCellCountAsync(4);

        var reopened = OpenDatabase();
        await reopened.InitializeAsync();
        var context = new SessionContext();
        using var api = new HttpApiDeviceClient(new HttpClient(), context);
        var reopenedStorage = TestStorage(reopened);
        var manager = new AuthenticationManager(api, reopenedStorage, context);
        var result = await manager.RestoreSessionAsync();

        if (isCurrent)
        {
            Assert.Equal(CommandAnswerCode.Success, result.Code);
            Assert.Equal(4, result.CellCount);
            Assert.Equal(session, context.Current);
        }
        else
        {
            Assert.Equal(CommandAnswerCode.InvalidToken, result.Code);
            Assert.Null(context.Current);
            Assert.Null(await reopenedStorage.GetSessionAsync());
        }

        Assert.Equal(4, await reopenedStorage.GetCellCountAsync());
    }

    private static DeviceStorage TestStorage(LocalDatabase database) => new(
        database,
        token => Encoding.UTF8.GetBytes("test:" + token),
        bytes => Encoding.UTF8.GetString(bytes)["test:".Length..]);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _directory.Delete(recursive: true);
    }
}
