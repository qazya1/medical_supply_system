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

    [Fact]
    public async Task InstallActivatesOnlyAfterSuccessAndKeepsPreviousInHistory()
    {
        var database = await InitializeAsync();
        var storage = new ScheduleStorage(database);
        var previous = await storage.SaveDraftAsync(Draft());
        await storage.ActivateScheduleAsync(previous, null);
        var id = await storage.SaveDraftAsync(Draft());
        var session = LoggedIn();
        var accepted = false;
        using var api = Api(session, async (message, _) =>
        {
            if (Command(message) == "GET_DEVICE_STATE")
            {
                return Reply(message, "SUCCESS", State("EXECUTION", previous));
            }

            Assert.Equal("SET_SCHEDULE", Command(message));
            var wire = message.GetProperty("data").GetProperty("entries")[0];
            Assert.Equal(new[] { "appointmentTime", "cellId" }, wire.EnumerateObject().Select(item => item.Name).Order());
            Assert.Equal(previous, (await storage.GetCurrentScheduleAsync())?.Id);
            Assert.True((await storage.GetDraftAsync())?.InstallationPending);
            return Reply(message, accepted ? "SUCCESS" : "CELL_OPEN");
        });
        var loading = Manager(api, storage, session, database);

        Assert.Equal(CommandAnswerCode.CellOpen, (await loading.PrepareLoadingAsync(id)).Code);
        Assert.False((await storage.GetDraftAsync())?.InstallationPending);
        Assert.Equal(previous, (await storage.GetCurrentScheduleAsync())?.Id);

        accepted = true;
        Assert.True((await loading.PrepareLoadingAsync(id)).IsSuccess);
        Assert.Equal(id, (await storage.GetCurrentScheduleAsync())?.Id);
        Assert.Equal(ScheduleLifecycle.Replaced, (await storage.GetScheduleAsync(previous))?.Status);
        Assert.Null(await storage.GetDraftAsync());
    }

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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstallationCanRecoverFromNonDeliveryOrAnOvertakingFirstRequest(bool knownUnsent)
    {
        var database = await InitializeAsync();
        var storage = new ScheduleStorage(database);
        var id = await storage.SaveDraftAsync(Draft());
        var session = LoggedIn();
        var sends = 0;
        var installed = false;
        using var api = Api(session, (message, _) =>
        {
            if (Command(message) == "GET_DEVICE_STATE")
            {
                return Task.FromResult(Reply(message, "SUCCESS",
                    installed ? State("AWAITING_LOADING", id) : State("IDLE", null)));
            }

            if (++sends == 1)
            {
                throw knownUnsent ? new HttpRequestException(HttpRequestError.NameResolutionError)
                    : new HttpRequestException("Test lost installation reply.");
            }

            // The first request won the race just after the retry preflight GET.
            installed = true;
            return Task.FromResult(Reply(message, "INVALID_DATA"));
        });
        var loading = Manager(api, storage, session, database);
        var first = await loading.PrepareLoadingAsync(id);
        Assert.Equal(!knownUnsent, first.IsStateUncertain);
        Assert.Equal(!knownUnsent, (await storage.GetDraftAsync())?.InstallationPending);
        if (knownUnsent)
        {
            Assert.Equal(id, await storage.SaveDraftAsync((await storage.GetDraftAsync())!));
        }
        else
        {
            Assert.True((await loading.PrepareLoadingAsync(id)).IsStateUncertain);
            Assert.Equal(1, sends);
            Assert.True((await loading.RetryInstallationAsync(id, loading.Snapshot!)).IsSuccess);
            Assert.Equal(2, sends);
            Assert.Equal(id, (await storage.GetCurrentScheduleAsync())?.Id);
        }
    }

    [Fact]
    public async Task ConfirmationIsIndependentAndIncompleteLoadingNeedsExplicitPermission()
    {
        var database = await InitializeAsync();
        var storage = new ScheduleStorage(database);
        var id = await storage.SaveDraftAsync(Draft(2));
        await storage.ActivateScheduleAsync(id, null);
        var active = Assert.IsType<Schedule>(await storage.GetCurrentScheduleAsync());
        var session = LoggedIn();
        var completed = false;
        using var api = Api(session, (message, _) =>
        {
            if (Command(message) == "GET_DEVICE_STATE")
            {
                return Task.FromResult(Reply(message, "SUCCESS", State("LOADING", id, [1])));
            }

            Assert.Equal("COMPLETE_LOADING", Command(message));
            Assert.Equal("scheduleId", Assert.Single(message.GetProperty("data").EnumerateObject()).Name);
            completed = true;
            return Task.FromResult(Reply(message, "SUCCESS"));
        });

        var loading = Manager(api, storage, session, database);
        await loading.ConfirmLoadedAsync(active.Entries[0].Id);
        var progress = await loading.GetLoadingProgressAsync(id);
        Assert.Equal([1], progress.OpenedCellIds);
        Assert.Equal([active.Entries[0].Id], progress.ConfirmedEntryIds);
        Assert.False((await loading.CompleteLoadingAsync(id, allowIncomplete: false)).IsSuccess);
        Assert.False(completed);
        Assert.True((await loading.CompleteLoadingAsync(id, allowIncomplete: true)).IsSuccess);
        Assert.True(completed);
        Assert.Equal(ActualIntakeStatus.Unknown, (await storage.GetIntakeEntryAsync(active.Entries[0].Id))?.ActualStatus);
    }

    [Fact]
    public async Task APreCloseExecutionOpeningCorrectsOnlySystemCancellation()
    {
        var database = await InitializeAsync();
        var storage = new ScheduleStorage(database);
        var events = new EventStorage(database);
        var old = await storage.SaveDraftAsync(Draft(2));
        await storage.ActivateScheduleAsync(old, null);
        var entries = (await storage.GetCurrentScheduleAsync())!.Entries;
        await storage.UpdateActualStatusAsync(entries[1].Id, ActualIntakeStatus.NotTaken);
        var replacement = await storage.SaveDraftAsync(Draft());
        var cutoff = _time.AddHours(-1);
        await storage.ActivateScheduleAsync(replacement, cutoff);
        Assert.Equal(ActualIntakeStatus.Cancelled, (await storage.GetIntakeEntryAsync(entries[0].Id))?.ActualStatus);

        await events.SaveEventsAsync([
            new DeviceEvent(1, DeviceEventType.CellOpened, cutoff.AddSeconds(-1), old, DeviceState.Loading, 1, null),
            new DeviceEvent(2, DeviceEventType.CellOpened, cutoff, old, DeviceState.Execution, 1, null),
        ]);
        Assert.Equal(ActualIntakeStatus.Cancelled, (await storage.GetIntakeEntryAsync(entries[0].Id))?.ActualStatus);

        await events.SaveEventsAsync([
            new DeviceEvent(3, DeviceEventType.CellOpened, cutoff.AddSeconds(-1), old, DeviceState.Execution, 1, null),
            new DeviceEvent(4, DeviceEventType.CellOpened, cutoff.AddSeconds(-1), old, DeviceState.Execution, 2, null),
        ]);
        Assert.Equal(ActualIntakeStatus.Unknown, (await storage.GetIntakeEntryAsync(entries[0].Id))?.ActualStatus);
        Assert.Equal(ActualIntakeStatus.NotTaken, (await storage.GetIntakeEntryAsync(entries[1].Id))?.ActualStatus);

        await storage.FinishScheduleAsync(replacement, cutoff);
        Assert.Null(await storage.GetCurrentScheduleAsync());
        Assert.Equal(ScheduleLifecycle.Finished, (await storage.GetScheduleAsync(replacement))?.Status);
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
