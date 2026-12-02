using System.Net.Http.Json;
using System.Text.Json;
using System.Collections.Concurrent;
using MedicationSystem.Shared;

namespace MedicationSystem.Client.Http;

public sealed class SessionAuthHandler(IHttpContextAccessor contextAccessor, IHttpClientFactory factory) : DelegatingHandler
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> RefreshLocks = new();
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var session = contextAccessor.HttpContext?.Session;
        if (session is null || session.GetString("token") is null) return await base.SendAsync(request, cancellationToken);
        if (!await RefreshSerializedAsync(session, expectedToken: null, force: false, cancellationToken)) return new HttpResponseMessage(System.Net.HttpStatusCode.Unauthorized);
        var sentToken = session.GetString("token");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", sentToken);
        var retry = await CloneAsync(request, cancellationToken);
        var response = await base.SendAsync(request, cancellationToken);
        if (response.StatusCode != System.Net.HttpStatusCode.Unauthorized || !await RefreshSerializedAsync(session, sentToken, force: true, cancellationToken)) { retry.Dispose(); return response; }
        response.Dispose();
        retry.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", session.GetString("token"));
        return await base.SendAsync(retry, cancellationToken);
    }

    private async Task<bool> RefreshSerializedAsync(ISession session, string? expectedToken, bool force, CancellationToken ct)
    {
        var gate = RefreshLocks.GetOrAdd(session.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            var current = session.GetString("token");
            if (expectedToken is not null && current != expectedToken) return true; // another request already rotated the session token
            if (!force && !TokenExpiresSoon(current)) return true;
            return await RefreshAsync(session, ct);
        }
        finally { gate.Release(); }
    }

    private async Task<bool> RefreshAsync(ISession session, CancellationToken ct)
    {
        var refresh = session.GetString("refresh"); var userId = session.GetInt32("userId");
        if (string.IsNullOrEmpty(refresh) || userId is null) { session.Clear(); return false; }
        try
        {
            var client = factory.CreateClient("api-raw");
            var response = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(userId.Value, refresh), ct);
            if (!response.IsSuccessStatusCode) { session.Clear(); return false; }
            var pair = (await response.Content.ReadFromJsonAsync<Response<AuthData>>(cancellationToken: ct))?.Data;
            if (pair is null) { session.Clear(); return false; }
            session.SetString("token", pair.AccessToken); session.SetString("refresh", pair.RefreshToken); return true;
        }
        catch (HttpRequestException) { return false; }
    }

    private static bool TokenExpiresSoon(string? token)
    {
        if (string.IsNullOrEmpty(token)) return false;
        try
        {
            var part = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
            part = part.PadRight((part.Length + 3) / 4 * 4, '=');
            using var json = JsonDocument.Parse(Convert.FromBase64String(part));
            return json.RootElement.TryGetProperty("exp", out var exp) && exp.GetInt64() <= DateTimeOffset.UtcNow.AddMinutes(1).ToUnixTimeSeconds();
        }
        catch { return true; }
    }

    private static async Task<HttpRequestMessage> CloneAsync(HttpRequestMessage source, CancellationToken ct)
    {
        var clone = new HttpRequestMessage(source.Method, source.RequestUri) { Version = source.Version, VersionPolicy = source.VersionPolicy };
        foreach (var header in source.Headers) clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        foreach (var option in source.Options) clone.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);
        if (source.Content is not null)
        {
            var content = new ByteArrayContent(await source.Content.ReadAsByteArrayAsync(ct));
            foreach (var header in source.Content.Headers) content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            clone.Content = content;
        }
        return clone;
    }
}
