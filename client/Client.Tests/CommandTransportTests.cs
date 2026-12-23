using System.Net;
using System.Text;
using System.Text.Json;
using Client.Core;
using Client.Infrastructure;
using Xunit;

namespace Client.Tests;

public sealed class CommandTransportTests
{
    [Fact]
    public async Task LoginSendsNoSessionTokenAndReadsTemporaryToken()
    {
        using var api = CreateClient(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/command", request.RequestUri!.AbsolutePath);
            Assert.Equal("application/json", request.Content!.Headers.ContentType?.MediaType);
            using var json = JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct));
            var message = json.RootElement;
            Assert.Equal("LOGIN", message.GetProperty("command").GetString());
            Assert.Equal(JsonValueKind.Null, message.GetProperty("clientSessionToken").ValueKind);
            Assert.Equal("operator", message.GetProperty("data").GetProperty("login").GetString());
            Assert.Equal("test-password", message.GetProperty("data").GetProperty("password").GetString());
            var id = message.GetProperty("messageId").GetInt64();
            Assert.True(id > 0);
            return JsonResponse($$$"""
                {"messageId":{{{id}}},"result":"PASSWORD_CHANGE_REQUIRED",
                 "data":{"token":"temporary-test","expiresAt":null,"cellCount":null}}
                """);
        });

        var reply = await api.LoginAsync("operator", "test-password");

        Assert.Equal(CommandAnswerCode.PasswordChangeRequired, reply.Code);
        Assert.Equal(new AuthData("temporary-test", null, null), reply.Data);
    }

    [Fact]
    public async Task ProtectedCommandReadsEventEnvelopeAndSendsCurrentToken()
    {
        using var api = CreateClient(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var message = json.RootElement;
            Assert.Equal("GET_EVENTS", message.GetProperty("command").GetString());
            Assert.Equal("test-session", message.GetProperty("clientSessionToken").GetString());
            Assert.Equal(100, message.GetProperty("data").GetProperty("limit").GetInt32());
            var id = message.GetProperty("messageId").GetInt64();
            return JsonResponse($$$"""
                {"messageId":{{{id}}},"result":"SUCCESS","data":{"events":[
                 {"eventId":12,"eventType":"CELL_OPENED","occurredAt":"2026-12-24T08:02:14",
                  "scheduleId":7,"deviceMode":"EXECUTION","data":{"cellId":1}}
                ]}}
                """);
        });

        var reply = await api.GetEventsAsync(100);

        Assert.Equal(CommandAnswerCode.Success, reply.Code);
        var item = Assert.Single(reply.Data!);
        Assert.Equal(new DeviceEvent(12, DeviceEventType.CellOpened,
            new DateTime(2026, 12, 24, 8, 2, 14), 7, DeviceState.Execution, 1, null), item);
    }

    [Fact]
    public async Task ChangePasswordUsesTemporaryTokenAndReadsOffsetSessionExpiry()
    {
        using var api = CreateClient(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var message = json.RootElement;
            Assert.Equal("CHANGE_PASSWORD", message.GetProperty("command").GetString());
            Assert.Equal(JsonValueKind.Null, message.GetProperty("clientSessionToken").ValueKind);
            var data = message.GetProperty("data");
            Assert.Equal("temporary-test", data.GetProperty("temporaryToken").GetString());
            Assert.Equal("new-test-password", data.GetProperty("newPassword").GetString());
            var id = message.GetProperty("messageId").GetInt64();
            return JsonResponse($$$"""
                {"messageId":{{{id}}},"result":"SUCCESS",
                 "data":{"token":"new-test-session","expiresAt":"2027-01-01T10:00:00+03:00","cellCount":7}}
                """);
        });

        var reply = await api.ChangePasswordAsync("temporary-test", "new-test-password");

        Assert.Equal(CommandAnswerCode.Success, reply.Code);
        Assert.Equal(new AuthData("new-test-session",
            new DateTimeOffset(2027, 1, 1, 10, 0, 0, TimeSpan.FromHours(3)), 7), reply.Data);
    }

    [Fact]
    public async Task CalendarTimeHasNoOffsetAndDeviceErrorIsReturned()
    {
        using var api = CreateClient(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var message = json.RootElement;
            Assert.Equal("SET_DEVICE_TIME", message.GetProperty("command").GetString());
            Assert.Equal("2026-12-24T08:02:14", message.GetProperty("data").GetProperty("currentTime").GetString());
            var id = message.GetProperty("messageId").GetInt64();
            return JsonResponse($$$"""{"messageId":{{{id}}},"result":"INVALID_MODE","data":null}""");
        });

        var reply = await api.SetDeviceTimeAsync(new DateTime(2026, 12, 24, 8, 2, 14, DateTimeKind.Local));

        Assert.Equal(CommandAnswerCode.InvalidMode, reply.Code);
    }

    [Fact]
    public async Task ReadsDeviceStateWithExplicitNullableFields()
    {
        using var api = CreateClient(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var id = json.RootElement.GetProperty("messageId").GetInt64();
            return JsonResponse($$$"""
                {"messageId":{{{id}}},"result":"SUCCESS","data":{
                 "mode":"AWAITING_LOADING","scheduleId":7,"cellsStates":["LOCKED","LOCKED"],
                 "selectedCellId":null,"loadingOpenedCells":[1],"timeSynchronized":false}}
                """);
        });

        var reply = await api.GetDeviceStateAsync();

        Assert.Equal(CommandAnswerCode.Success, reply.Code);
        var state = Assert.IsType<DeviceStateInfo>(reply.Data);
        Assert.Equal(DeviceState.AwaitingLoading, state.Mode);
        Assert.Equal(7, state.ScheduleId);
        Assert.Equal([CellState.Locked, CellState.Locked], state.CellsStates);
        Assert.Null(state.SelectedCellId);
        Assert.Equal([1], state.LoadingOpenedCells);
        Assert.False(state.TimeSynchronized);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RejectsWrongMessageIdOrMalformedResponse(bool validJson)
    {
        using var api = CreateClient(async (request, ct) =>
        {
            if (!validJson)
            {
                return JsonResponse("{");
            }

            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var incorrectId = json.RootElement.GetProperty("messageId").GetInt64() + 1;
            return JsonResponse($$$"""{"messageId":{{{incorrectId}}},"result":"ERROR","data":null}""");
        });

        await Assert.ThrowsAsync<InvalidDataException>(() => api.GetDeviceStateAsync());
    }

    [Fact]
    public async Task HttpErrorRetainsStatusCode()
    {
        using var api = CreateClient((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.UnsupportedMediaType)));

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => api.GetDeviceStateAsync());

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, error.StatusCode);
    }

    [Fact]
    public async Task CallerCancellationCancelsInFlightRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var api = CreateClient(async (_, ct) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("The request should have been cancelled.");
        });
        using var cancellation = new CancellationTokenSource();

        var pending = api.GetDeviceStateAsync(cancellation.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
    }

    private static HttpApiDeviceClient CreateClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    {
        var session = new SessionContext();
        session.Set(new Session("operator", "test-session", DateTimeOffset.UtcNow.AddDays(1)));
        return new HttpApiDeviceClient(new HttpClient(new StubHandler(send))
        {
            BaseAddress = new Uri("http://127.0.0.1:5000")
        }, session);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json")
    };

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        {
            _send = send;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            _send(request, cancellationToken);
    }
}
