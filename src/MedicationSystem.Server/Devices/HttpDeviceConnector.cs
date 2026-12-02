using System.Net.Http.Json;
using MedicationSystem.Shared;

namespace MedicationSystem.Server.Devices;

public interface IRealDeviceConnector
{
    Task<bool?> SubmitAsync(DeviceCommand command, CancellationToken ct = default);
}

public sealed class HttpDeviceConnector(HttpClient http, IConfiguration configuration) : IRealDeviceConnector
{
    private readonly string _baseUrl = configuration["Simulator:BaseUrl"] ?? "http://127.0.0.1:5102";
    private readonly string _key = configuration["Device:MachineKey"] ?? "local-device-key-change-me";
    private readonly TimeSpan _httpTimeout = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Simulator:HttpTimeoutSeconds", 5), 1, 60));

    public Task<DeviceCommandResult?> UnlockAsync(int device, int cell, bool allowSwitch = false, CancellationToken ct = default) =>
        SendAsync(new DeviceCommand(Guid.NewGuid(), device, cell, DeviceCommandType.Unlock, allowSwitch), ct);

    public Task<DeviceCommandResult?> LockAsync(int device, int cell, CancellationToken ct = default) =>
        SendAsync(new DeviceCommand(Guid.NewGuid(), device, cell, DeviceCommandType.Lock), ct);

    public Task<DeviceCommandResult?> LockAllAsync(int device, CancellationToken ct = default) =>
        SendAsync(new DeviceCommand(Guid.NewGuid(), device, 0, DeviceCommandType.LockAll), ct);

    public async Task<bool?> SubmitAsync(DeviceCommand command, CancellationToken ct = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/internal/commands")
        {
            Content = JsonContent.Create(command)
        };
        request.Headers.Add("X-Device-Key", _key);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_httpTimeout);
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.Accepted) return true;
            if ((int)response.StatusCode is >= 400 and < 500) return false;
            return null;
        }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    private async Task<DeviceCommandResult?> SendAsync(DeviceCommand command, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/internal/commands/sync")
        {
            Content = JsonContent.Create(command)
        };
        request.Headers.Add("X-Device-Key", _key);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_httpTimeout);
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            var result = await response.Content.ReadFromJsonAsync<DeviceCommandResult>(cancellationToken: timeout.Token);
            return result is not null && DeviceCommandResultValidator.IsConsistent(command, result) ? result : null;
        }
        catch (HttpRequestException) { return null; }
        catch (System.Text.Json.JsonException) { return null; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }
}
