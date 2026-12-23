using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Client.Core;
using Client.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;
using AuthenticationManager = Client.Core.AuthenticationManager;

namespace Client.Tests;

public sealed class LoadingTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("medsys-loading-");
    private readonly DateTime _time = new(2031, 1, 1, 10, 0, 0);

    /// <summary>
    /// T-06. UC-03. Согласование после потери ответа установки.
    /// Подмена HTTP теряет ответ SET_SCHEDULE и сначала возвращает снимок IDLE.
    /// Повторно открыть SQLite, проверить запрет правки и замены защищённой
    /// версии, затем показать нужный план в AWAITING_LOADING. Клиент активирует
    /// сохранённый черновик по снимку, отправив SET_SCHEDULE ровно один раз.
    /// </summary>
    [Fact]
    public async Task LostInstallResponseProtectsVersionAcrossReopenAndOnlyReconciles()
    {
        var database = await InitializeAsync();
        var storage = new ScheduleStorage(database);
        var id = await storage.SaveDraftAsync(Draft());
        var session = LoggedIn();
        var commands = 0;
        var visible = false;
        using var api = Api(session, (message, _) =>
        {
            if (Command(message) == "SET_SCHEDULE")
            {
                commands++;
                throw new HttpRequestException("Test lost installation reply.");
            }

            return Task.FromResult(Reply(message, "SUCCESS",
                visible ? State("AWAITING_LOADING", id) : State("IDLE", null)));
        });

        Assert.True((await Manager(api, storage, session, database).PrepareLoadingAsync(id)).IsStateUncertain);

        var reopened = new ScheduleStorage(await InitializeAsync());
        var pending = Assert.IsType<Schedule>(await reopened.GetDraftAsync());
        Assert.True(pending.InstallationPending);
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.SaveDraftAsync(pending));
        await Assert.ThrowsAsync<InvalidOperationException>(() => reopened.SaveDraftAsync(Draft()));

        visible = true;
        Assert.True((await Manager(api, reopened, session, database).PrepareLoadingAsync(id)).IsSuccess);
        Assert.Equal(1, commands);
        Assert.Equal(id, (await reopened.GetCurrentScheduleAsync())?.Id);
    }

    private Schedule Draft(int count = 1) => new()
    {
        Entries = Enumerable.Range(1, count).Select(cell => new ScheduleEntry
        {
            AppointmentTime = _time,
            CellId = cell,
            Doses = [new MedicationDose("Example", 1)]
        }).ToList()
    };

    private static SessionContext LoggedIn()
    {
        var session = new SessionContext();
        session.Set(new Session("operator", "test-token", DateTimeOffset.UtcNow.AddDays(1)));
        return session;
    }

    private static LoadingManager Manager(
        HttpApiDeviceClient api, ScheduleStorage storage, SessionContext session, LocalDatabase database) =>
        new(api, storage, new DeviceStateManager(api), new AuthenticationManager(api,
            new DeviceStorage(database, Encoding.UTF8.GetBytes, Encoding.UTF8.GetString), session), session);

    private async Task<LocalDatabase> InitializeAsync()
    {
        var database = new LocalDatabase(Path.Combine(_directory.FullName, "client.db"));
        await database.InitializeAsync();
        return database;
    }

    private static string? Command(JsonElement message) => message.GetProperty("command").GetString();

    private static object State(string mode, long? scheduleId, int[]? opened = null) => new
    {
        mode, scheduleId, cellsStates = new[] { "LOCKED", "LOCKED" }, selectedCellId = (int?)null,
        loadingOpenedCells = opened ?? (mode == "AWAITING_LOADING" ? [] : null),
        timeSynchronized = mode is "LOADING" or "EXECUTION"
    };

    private static HttpResponseMessage Reply(JsonElement message, string result, object? data = null) =>
        new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new { messageId = message.GetProperty("messageId").GetInt64(), result, data })
        };

    private static HttpApiDeviceClient Api(
        SessionContext session, Func<JsonElement, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new HttpClient(new Handler(send)) { BaseAddress = new Uri("http://127.0.0.1:5000") }, session);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _directory.Delete(recursive: true);
    }

    private sealed class Handler : HttpMessageHandler
    {
        private readonly Func<JsonElement, CancellationToken, Task<HttpResponseMessage>> _send;

        public Handler(Func<JsonElement, CancellationToken, Task<HttpResponseMessage>> send)
        {
            _send = send;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            return await _send(json.RootElement, cancellationToken);
        }
    }
}
