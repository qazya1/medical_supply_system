using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Client.Core;
using Client.Infrastructure;
using Xunit;
using HttpStatusCode = System.Net.HttpStatusCode;

namespace Client.Tests;

public sealed class AuthenticationTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("medsys-auth-");

    /// <summary>
    /// T-16. UC-01. Нечитаемый защищённый токен.
    /// Подмена расшифровки вызывает CryptographicException.
    /// Восстановление сессии отклоняется без потери настроек и черновика;
    /// новый вход сохраняет действительную сессию.
    /// </summary>
    [Fact]
    public async Task UnreadableProtectedTokenReturnsToLoginAndPreservesLocalData()
    {
        var database = await InitializeDatabaseAsync();
        var storage = CreateStorage(database);
        await storage.SaveSessionAsync(new Session("operator", "test-old", DateTimeOffset.UtcNow.AddDays(1)), 4);
        var schedules = new ScheduleStorage(database);
        var draftId = await schedules.SaveDraftAsync(new Schedule
        {
            Entries = [new ScheduleEntry
            {
                AppointmentTime = new DateTime(2030, 1, 1, 8, 0, 0),
                CellId = 1,
                Doses = [new MedicationDose("Example", 1)]
            }]
        });

        var context = new SessionContext();
        using var api = CreateClient(context, new AuthHandler(("LOGIN", "SUCCESS", OrdinaryData())));
        var unreadable = new DeviceStorage(database, token => Encoding.UTF8.GetBytes("test-protected:" + token),
            _ => throw new CryptographicException("Test token cannot be decrypted."));
        var auth = new AuthenticationManager(api, unreadable, context);

        Assert.Equal(CommandAnswerCode.InvalidToken, (await auth.RestoreSessionAsync()).Code);
        Assert.Null(context.Current);
        Assert.Equal(4, await storage.GetCellCountAsync());
        Assert.Equal(draftId, (await schedules.GetDraftAsync())?.Id);
        Assert.Equal(CommandAnswerCode.Success, (await auth.LoginAsync("operator", "test-password")).Code);
        Assert.Equal(context.Current, await storage.GetSessionAsync());
        Assert.Equal(draftId, (await schedules.GetDraftAsync())?.Id);
    }

    private async Task<LocalDatabase> InitializeDatabaseAsync()
    {
        var database = new LocalDatabase(Path.Combine(_directory.FullName, "client.db"));
        await database.InitializeAsync();
        return database;
    }

    private static DeviceStorage CreateStorage(LocalDatabase database) => new(
        database,
        token => Encoding.UTF8.GetBytes("test-protected:" + token),
        bytes => Encoding.UTF8.GetString(bytes)["test-protected:".Length..]);

    private static HttpApiDeviceClient CreateClient(SessionContext context, HttpMessageHandler handler) =>
        new(new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:5000") }, context);

    private static object OrdinaryData() => new
    {
        token = "test-ordinary",
        expiresAt = DateTimeOffset.UtcNow.AddDays(1),
        cellCount = 7
    };

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        _directory.Delete(recursive: true);
    }

    private sealed class AuthHandler : HttpMessageHandler
    {
        private readonly Queue<(string Command, string Result, object? Data)> _responses;

        public AuthHandler(params (string Command, string Result, object? Data)[] responses)
        {
            _responses = new Queue<(string, string, object?)>(responses);
        }

        public List<string> TemporaryTokens { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var message = json.RootElement;
            var (command, result, data) = _responses.Dequeue();
            Assert.Equal(command, message.GetProperty("command").GetString());
            if (command == "CHANGE_PASSWORD")
            {
                TemporaryTokens.Add(message.GetProperty("data").GetProperty("temporaryToken").GetString()!);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { messageId = message.GetProperty("messageId").GetInt64(), result, data })
            };
        }
    }
}
