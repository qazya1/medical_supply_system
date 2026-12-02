using System.Net.Http.Json;
using System.Text.Json;
using MedicationSystem.Shared;

namespace MedicationSystem.DeviceSimulator.Simulation;

public sealed class HttpSimulatorTransport(IHttpClientFactory clients, IConfiguration configuration, IHostEnvironment environment) : ISimulatorTransport
{
    private const int DeliveryAttempts = 4;
    private readonly string _serverUrl = (configuration["ServerUrl"] ?? "http://127.0.0.1:5100").TrimEnd('/');
    private readonly string _machineKey = configuration["Device:MachineKey"] ?? "local-device-key-change-me";

    public async Task<bool> PublishTransitionAsync(CellTransition transition, CancellationToken cancellationToken = default)
    {
        var stateEvent = new CellStateChangedEvent(Guid.NewGuid(), transition.DeviceId, transition.CellId,
            transition.State, await GetEventTimeAsync(true, cancellationToken));
        return await PostWithRetryAsync($"{_serverUrl}/api/device/{transition.DeviceId}/cells/{transition.CellId}/state",
            stateEvent, cancellationToken);
    }

    public async Task<bool> PublishCommandResultAsync(DeviceCommandResult result, CancellationToken cancellationToken = default)
    {
        return await PostWithRetryAsync($"{_serverUrl}/api/device-events/command-result", result, cancellationToken);
    }

    private async Task<bool> PostWithRetryAsync<T>(string url, T payload, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < DeliveryAttempts; attempt++)
        {
            try
            {
                using var response = await CreateClient().PostAsJsonAsync(url, payload, cancellationToken);
                if (response.IsSuccessStatusCode) return true;
            }
            catch (HttpRequestException) { }

            if (attempt + 1 < DeliveryAttempts)
                await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)), cancellationToken);
        }
        return false;
    }

    public async Task<DateTimeOffset> GetEventTimeAsync(bool useDevelopmentClock, CancellationToken cancellationToken = default)
    {
        if (useDevelopmentClock && environment.IsDevelopment())
        {
            try
            {
                var client = CreateClient();
                using var response = await client.GetAsync($"{_serverUrl}/api/dev/time/now", cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                    using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                    return document.RootElement.GetProperty("occurredAt").GetDateTimeOffset();
                }
            }
            catch (HttpRequestException) { }
            catch (JsonException) { }
        }
        return DateTimeOffset.UtcNow;
    }

    private HttpClient CreateClient()
    {
        var client = clients.CreateClient();
        client.DefaultRequestHeaders.Remove("X-Device-Key");
        client.DefaultRequestHeaders.Add("X-Device-Key", _machineKey);
        return client;
    }
}
