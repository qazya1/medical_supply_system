using System.Text.Json;
using Client.Core;

namespace Client.Infrastructure;

public sealed record ClientMessage(
    long MessageId,
    string? ClientSessionToken,
    CommandType Command,
    JsonElement? Data);

public sealed record ClientAnswer(long MessageId, CommandAnswerCode Result, JsonElement? Data);
