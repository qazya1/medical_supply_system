using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Client.Core;

namespace Client.Infrastructure;

public sealed class HttpApiDeviceClient : IApiDeviceClient, IDisposable
{
    private const string CalendarFormat = "yyyy-MM-dd'T'HH:mm:ss";

    private static readonly JsonSerializerOptions WireOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters =
        {
            new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseUpper, allowIntegerValues: false)
        }
    };

    private static long _nextMessageId;
    private readonly HttpClient _httpClient;
    private readonly SessionContext _session;

    public HttpApiDeviceClient(HttpClient httpClient, SessionContext session)
    {
        _httpClient = httpClient;
        // A per-command deadline also covers reading and parsing the response body.
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
        _session = session;
    }

    public async Task<DeviceReply<AuthData>> LoginAsync(
        string login, string password, CancellationToken cancellationToken = default)
    {
        var answer = await SendAsync(CommandType.Login, new { login, password }, cancellationToken)
            .ConfigureAwait(false);
        return ParseAnswer(answer, data => ReadAuth(data, answer.Result), allowPasswordChange: true);
    }

    public async Task<DeviceReply<AuthData>> ChangePasswordAsync(
        string tempToken, string password, CancellationToken cancellationToken = default)
    {
        var answer = await SendAsync(CommandType.ChangePassword,
            new { temporaryToken = tempToken, newPassword = password }, cancellationToken)
            .ConfigureAwait(false);
        return ParseAnswer(answer, data => ReadAuth(data, answer.Result));
    }

    public async Task<DeviceReply<DeviceStateInfo>> GetDeviceStateAsync(
        CancellationToken cancellationToken = default)
    {
        var answer = await SendAsync(CommandType.GetDeviceState, null, cancellationToken)
            .ConfigureAwait(false);
        return ParseAnswer(answer, ReadDeviceState);
    }

    public Task<DeviceReply> SetScheduleAsync(
        long scheduleId,
        IReadOnlyList<DeviceScheduleEntry> entries,
        CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.SetSchedule, new
        {
            scheduleId,
            entries = entries.Select(entry => new
            {
                entry.CellId,
                AppointmentTime = FormatCalendarTime(entry.AppointmentTime)
            })
        }, cancellationToken);

    public Task<DeviceReply> FinishScheduleAsync(long scheduleId, CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.FinishSchedule, new { scheduleId }, cancellationToken);

    public Task<DeviceReply> StartLoadingAsync(long scheduleId, CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.StartLoading, new { scheduleId }, cancellationToken);

    public Task<DeviceReply> SetDeviceTimeAsync(DateTime currentTime, CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.SetDeviceTime,
            new { currentTime = FormatCalendarTime(currentTime) }, cancellationToken);

    public Task<DeviceReply> SelectLoadingCellAsync(
        long scheduleId, int cellId, CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.SelectLoadingCell, new { scheduleId, cellId }, cancellationToken);

    public Task<DeviceReply> CompleteLoadingAsync(long scheduleId, CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.CompleteLoading, new { scheduleId }, cancellationToken);

    public Task<DeviceReply> CancelLoadingAsync(long scheduleId, CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.CancelLoading, new { scheduleId }, cancellationToken);

    public async Task<DeviceReply<IReadOnlyList<DeviceEvent>>> GetEventsAsync(
        int limit, CancellationToken cancellationToken = default)
    {
        var answer = await SendAsync(CommandType.GetEvents, new { limit }, cancellationToken)
            .ConfigureAwait(false);
        return ParseAnswer<IReadOnlyList<DeviceEvent>>(answer,
            data => data.GetProperty("events").EnumerateArray().Select(ReadEvent).ToArray());
    }

    public Task<DeviceReply> AcknowledgeEventsAsync(
        IReadOnlyList<long> eventIds, CancellationToken cancellationToken = default) =>
        SendWithoutDataAsync(CommandType.AcknowledgeEvents, new { eventIds }, cancellationToken);

    private async Task<DeviceReply> SendWithoutDataAsync(
        CommandType command, object? data, CancellationToken cancellationToken)
    {
        var answer = await SendAsync(command, data, cancellationToken).ConfigureAwait(false);
        if (answer.Data is not null || answer.Result == CommandAnswerCode.PasswordChangeRequired)
        {
            throw new InvalidDataException("This device command must return null data.");
        }

        return new DeviceReply(answer.Result);
    }

    private async Task<ClientAnswer> SendAsync(
        CommandType command, object? data, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var messageId = Interlocked.Increment(ref _nextMessageId);
        if (messageId <= 0)
        {
            throw new InvalidOperationException("The process has exhausted device message IDs.");
        }

        var token = command is CommandType.Login or CommandType.ChangePassword
            ? null
            : _session.Current?.Token;
        var payload = data is null ? (JsonElement?)null : JsonSerializer.SerializeToElement(data, WireOptions);
        var message = new ClientMessage(messageId, token, command, payload);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/command")
        {
            Content = JsonContent.Create(message, options: WireOptions)
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(command == CommandType.ChangePassword ? 45 : 5));

        try
        {
            using var response = await _httpClient.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new HttpRequestException("Unexpected HTTP status from device.", null, response.StatusCode);
            }

            var contentType = response.Content.Headers.ContentType;
            if (contentType is null
                || !string.Equals(contentType.MediaType, "application/json", StringComparison.OrdinalIgnoreCase)
                || (contentType.CharSet is { } charset
                    && !string.Equals(charset.Trim('"'), "utf-8", StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException("Device response must be UTF-8 application/json.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            return await ReadEnvelopeAsync(stream, messageId, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            throw new TimeoutException("Timed out waiting for the device response.");
        }
    }

    private static async Task<ClientAnswer> ReadEnvelopeAsync(
        Stream stream, long messageId, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            var envelope = document.RootElement;
            if (envelope.GetProperty("messageId").GetInt64() != messageId)
            {
                throw new InvalidDataException("Device response message ID does not match the request.");
            }

            var result = ReadEnum<CommandAnswerCode>(envelope.GetProperty("result"));
            var responseData = envelope.GetProperty("data");
            if (responseData.ValueKind is not (JsonValueKind.Object or JsonValueKind.Null)
                || (result is not (CommandAnswerCode.Success or CommandAnswerCode.PasswordChangeRequired)
                    && responseData.ValueKind != JsonValueKind.Null))
            {
                throw new InvalidDataException("Device response data does not match its result.");
            }

            return new ClientAnswer(messageId, result,
                responseData.ValueKind == JsonValueKind.Null ? null : responseData.Clone());
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException
                                      or FormatException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid device response envelope.");
        }
    }

    private static DeviceReply<T> ParseAnswer<T>(
        ClientAnswer answer, Func<JsonElement, T> parse, bool allowPasswordChange = false)
    {
        if (answer.Result == CommandAnswerCode.PasswordChangeRequired && !allowPasswordChange)
        {
            throw new InvalidDataException("Unexpected password change requirement from device.");
        }

        if (answer.Result is not (CommandAnswerCode.Success or CommandAnswerCode.PasswordChangeRequired))
        {
            return new DeviceReply<T>(answer.Result);
        }

        try
        {
            return new DeviceReply<T>(answer.Result, parse(answer.Data
                ?? throw new InvalidDataException("Device response is missing its data.")));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException
                                      or FormatException or KeyNotFoundException)
        {
            throw new InvalidDataException("Invalid device response data.");
        }
    }

    private static AuthData ReadAuth(JsonElement data, CommandAnswerCode result)
    {
        var token = ReadString(data.GetProperty("token"));
        var expiresAt = data.GetProperty("expiresAt");
        var cellCount = data.GetProperty("cellCount");
        if (result == CommandAnswerCode.PasswordChangeRequired
            && expiresAt.ValueKind == JsonValueKind.Null && cellCount.ValueKind == JsonValueKind.Null)
        {
            return new AuthData(token, null, null);
        }

        if (result != CommandAnswerCode.Success)
        {
            throw new InvalidDataException("A temporary token must not carry ordinary session data.");
        }

        var timestamp = ReadString(expiresAt);
        if (!timestamp.EndsWith('Z') && (timestamp.Length < 6 || timestamp[^6] is not ('+' or '-')))
        {
            throw new InvalidDataException("Session expiration requires a timezone offset.");
        }

        return new AuthData(token, expiresAt.GetDateTimeOffset(), ReadPositiveInt(cellCount));
    }

    private static DeviceStateInfo ReadDeviceState(JsonElement data)
    {
        var opened = data.GetProperty("loadingOpenedCells");
        var cells = data.GetProperty("cellsStates").EnumerateArray().Select(ReadEnum<CellState>).ToArray();
        return new DeviceStateInfo(
            ReadEnum<DeviceState>(data.GetProperty("mode")),
            ReadNullableId(data.GetProperty("scheduleId")),
            cells,
            ReadNullableCell(data.GetProperty("selectedCellId")),
            opened.ValueKind == JsonValueKind.Null ? null : opened.EnumerateArray().Select(ReadPositiveInt).ToArray(),
            data.GetProperty("timeSynchronized").GetBoolean());
    }

    private static DeviceEvent ReadEvent(JsonElement element)
    {
        var eventType = ReadEnum<DeviceEventType>(element.GetProperty("eventType"));
        var data = element.GetProperty("data");
        var (cellId, errorCode) = eventType switch
        {
            DeviceEventType.LoadingRequired when data.ValueKind == JsonValueKind.Null => ((int?)null, (string?)null),
            DeviceEventType.LoadingRequired => throw new InvalidDataException("Unexpected loading event data."),
            DeviceEventType.DeviceError => (ReadNullableCell(data.GetProperty("cellId")),
                ReadString(data.GetProperty("errorCode"))),
            _ => ((int?)ReadPositiveInt(data.GetProperty("cellId")), null)
        };
        return new DeviceEvent(
            ReadId(element.GetProperty("eventId")),
            eventType,
            DateTime.ParseExact(ReadString(element.GetProperty("occurredAt")), CalendarFormat,
                CultureInfo.InvariantCulture),
            ReadNullableId(element.GetProperty("scheduleId")),
            ReadEnum<DeviceState>(element.GetProperty("deviceMode")),
            cellId,
            errorCode);
    }

    private static T ReadEnum<T>(JsonElement element) where T : struct, Enum
    {
        var name = ReadString(element);
        foreach (var value in Enum.GetValues<T>())
        {
            if (JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString()) == name)
            {
                return value;
            }
        }

        throw new InvalidDataException("Unrecognized device protocol enum value.");
    }

    private static string ReadString(JsonElement element) =>
        element.GetString() is { Length: > 0 } value
            ? value
            : throw new InvalidDataException("Device field must be a non-empty string.");

    private static long ReadId(JsonElement element) =>
        element.TryGetInt64(out var id) && id > 0
            ? id
            : throw new InvalidDataException("Invalid device ID.");

    private static long? ReadNullableId(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? null : ReadId(element);

    private static int ReadPositiveInt(JsonElement element) =>
        element.TryGetInt32(out var value) && value > 0
            ? value
            : throw new InvalidDataException("Expected a positive integer.");

    private static int? ReadNullableCell(JsonElement element) =>
        element.ValueKind == JsonValueKind.Null ? null : ReadPositiveInt(element);

    private static string FormatCalendarTime(DateTime time) => time.ToString(CalendarFormat, CultureInfo.InvariantCulture);

    public void Dispose() => _httpClient.Dispose();
}
