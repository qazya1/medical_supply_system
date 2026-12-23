using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Client.Core;
using Client.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;
using AuthenticationManager = Client.Core.AuthenticationManager;

namespace Client.Tests;

public sealed class EventReceiverTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("medsys-events-");

    [Fact]
    public async Task LostAckRepeatsBatchWithoutDuplicateRowsOrNotifications()
    {
        var database = await OpenDatabaseAsync();
        var events = new EventStorage(database);
        var context = new SessionContext();
        var device = await SetSessionAsync(database, context);
        var ackCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ackCount = 0;
        var getCount = 0;
        using var api = Api(context, async (message, _) =>
        {
            switch (Command(message))
            {
                case "GET_EVENTS":
                    Assert.Equal(100, message.GetProperty("data").GetProperty("limit").GetInt32());
                    getCount++;
                    return Reply(message, "SUCCESS", Batch());

                case "ACKNOWLEDGE_EVENTS":
                    var persisted = await events.ReadEventsAsync(null, null);
                    Assert.Equal([17, 18], persisted.Select(item => item.EventId));
                    Assert.Equal([17L, 18L],
                        message.GetProperty("data").GetProperty("eventIds").EnumerateArray().Select(id => id.GetInt64()));
                    if (++ackCount == 1)
                    {
                        throw new HttpRequestException("Test lost ACK");
                    }

                    ackCompleted.TrySetResult();
                    return Reply(message, "SUCCESS");

                default:
                    throw new InvalidOperationException("Unexpected test command.");
            }
        });

        var state = new DeviceStateManager(api);
        var receiver = Receiver(api, events, device, state, context);
        var notifications = new List<IReadOnlyList<DeviceEvent>>();
        var staleAtNotification = false;
        receiver.EventsReceived += (_, _) => throw new InvalidOperationException("Test observer failure");
        receiver.EventsReceived += (_, batch) =>
        {
            staleAtNotification = state.IsStale;
            notifications.Add(batch);
        };
        using var cancellation = new CancellationTokenSource();
        var run = receiver.RunAsync(cancellation.Token);
        try
        {
            await ackCompleted.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally
        {
            cancellation.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.True(getCount >= 2);
        Assert.Equal(2, ackCount);
        Assert.Equal(2, Assert.Single(notifications).Count);
        Assert.True(staleAtNotification);
        Assert.Equal(17, Assert.Single(await events.ReadEventsAsync(71, 1)).EventId);
        Assert.Empty(await events.ReadEventsAsync(71, 2));
        Assert.Empty(await events.ReadEventsAsync(100, null));

        // A replay with a different payload is still the same event, by ID.
        var existing = Assert.Single(await events.ReadEventsAsync(71, 1));
        Assert.Empty(await events.SaveEventsAsync([existing with { CellId = 3 }]));
        Assert.Empty(await events.ReadEventsAsync(71, 3));
    }

    [Fact]
    public async Task FailedCommitRollsBackBatchAndPreventsAck()
    {
        var database = await OpenDatabaseAsync();
        var events = new EventStorage(database);
        await using (var db = database.CreateContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER reject_test_event BEFORE INSERT ON DeviceEvents
                WHEN NEW.EventId = 18 BEGIN SELECT RAISE(ABORT, 'test write failure'); END
                """);
        }

        var context = new SessionContext();
        var device = await SetSessionAsync(database, context);
        var ackCount = 0;
        using var api = Api(context, (message, _) =>
        {
            if (Command(message) == "ACKNOWLEDGE_EVENTS")
            {
                Interlocked.Increment(ref ackCount);
            }

            return Task.FromResult(Reply(message, "SUCCESS", Batch()));
        });

        var receiver = Receiver(api, events, device, new DeviceStateManager(api), context);
        var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notifications = 0;
        receiver.EventsReceived += (_, _) => notifications++;
        receiver.SynchronizationStatusChanged += (_, ready) =>
        {
            if (!ready)
            {
                failed.TrySetResult();
            }
        };

        using var cancellation = new CancellationTokenSource();
        var run = receiver.RunAsync(cancellation.Token);
        try
        {
            await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            cancellation.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(0, ackCount);
        Assert.Equal(0, notifications);
        Assert.Empty(await events.ReadEventsAsync(null, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidTokenStopsPollingAndClearsSession(bool rejectedOnGet)
    {
        var database = await OpenDatabaseAsync();
        var events = new EventStorage(database);
        var context = new SessionContext();
        var device = await SetSessionAsync(database, context);
        var commands = new List<string>();
        using var api = Api(context, (message, _) =>
        {
            commands.Add(Command(message));
            return Task.FromResult(commands.Count == 1 && !rejectedOnGet
                ? Reply(message, "SUCCESS", Batch())
                : Reply(message, "INVALID_TOKEN"));
        });
        var receiver = Receiver(api, events, device, new DeviceStateManager(api), context);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await receiver.RunAsync(cancellation.Token);

        Assert.Equal(rejectedOnGet ? ["GET_EVENTS"] : new[] { "GET_EVENTS", "ACKNOWLEDGE_EVENTS" }, commands);
        Assert.Null(context.Current);
        Assert.Null(await device.GetSessionAsync());
        Assert.Equal(rejectedOnGet ? 0 : 2, (await events.ReadEventsAsync(null, null)).Count);
    }

    [Fact]
    public async Task LateInvalidTokenCannotClearReplacementSession()
    {
        var database = await OpenDatabaseAsync();
        var context = new SessionContext();
        var device = await SetSessionAsync(database, context);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var api = Api(context, async (message, ct) =>
        {
            if (Command(message) == "LOGIN")
            {
                return Reply(message, "SUCCESS", new
                {
                    token = "test-new-event-session", expiresAt = DateTimeOffset.UtcNow.AddDays(1), cellCount = 3
                });
            }

            entered.TrySetResult();
            await release.Task.WaitAsync(ct);
            return Reply(message, "INVALID_TOKEN");
        });

        var auth = new AuthenticationManager(api, device, context);
        var receiver = new EventsReceiver(api, new EventStorage(database), auth, new DeviceStateManager(api),
            context, TimeSpan.FromSeconds(2));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var run = receiver.RunAsync(cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(CommandAnswerCode.Success, (await auth.LoginAsync("operator", "test-password")).Code);
        }
        finally
        {
            release.TrySetResult();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal("test-new-event-session", context.Current?.Token);
        Assert.Equal(context.Current, await device.GetSessionAsync());
    }

    [Fact]
    public async Task CancellationStopsInFlightGetAndNoSecondLoopCanStart()
    {
        var database = await OpenDatabaseAsync();
        var context = new SessionContext();
        var device = await SetSessionAsync(database, context);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var api = Api(context, async (_, ct) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Expected cancellation.");
        });
        var receiver = Receiver(api, new EventStorage(database), device, new DeviceStateManager(api), context);
        using var cancellation = new CancellationTokenSource();
        var run = receiver.RunAsync(cancellation.Token);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.ThrowsAsync<InvalidOperationException>(() => receiver.RunAsync(cancellation.Token));
        }
        finally
        {
            cancellation.Cancel();
            await run.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.NotNull(context.Current);
    }

    private static EventsReceiver Receiver(
        HttpApiDeviceClient api, EventStorage events, DeviceStorage device,
        DeviceStateManager state, SessionContext session) =>
        new(api, events, new AuthenticationManager(api, device, session), state, session, TimeSpan.FromSeconds(2));

    private async Task<LocalDatabase> OpenDatabaseAsync()
    {
        var database = new LocalDatabase(Path.Combine(_directory.FullName, "client.db"));
        await database.InitializeAsync();
        return database;
    }

    private static async Task<DeviceStorage> SetSessionAsync(LocalDatabase database, SessionContext context)
    {
        var storage = new DeviceStorage(database,
            token => Encoding.UTF8.GetBytes("test:" + token),
            bytes => Encoding.UTF8.GetString(bytes)["test:".Length..]);
        var session = new Session("operator", "test-events-session", DateTimeOffset.UtcNow.AddDays(1));
        await storage.SaveSessionAsync(session);
        context.Set(session);
        return storage;
    }

    private static string Command(JsonElement message) =>
        message.GetProperty("command").GetString() ?? throw new InvalidDataException("Test command is missing.");

    private static object Batch() => new
    {
        events = new object[]
        {
            new
            {
                eventId = 17, eventType = "CELL_OPENED", occurredAt = "2026-12-24T08:02:14",
                scheduleId = 71, deviceMode = "EXECUTION", data = new { cellId = 1 }
            },
            new
            {
                eventId = 18, eventType = "DEVICE_ERROR", occurredAt = "2026-12-24T08:02:15",
                scheduleId = (long?)null, deviceMode = "IDLE", data = new { errorCode = "STORAGE_ERROR", cellId = (int?)null }
            }
        }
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
