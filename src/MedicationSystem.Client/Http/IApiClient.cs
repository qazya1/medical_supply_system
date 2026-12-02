using System.Net.Http.Json;

namespace MedicationSystem.Client.Http;

public interface IApiClient
{
    Task<HttpResponseMessage> GetAsync(string requestUri, CancellationToken cancellationToken = default);
    Task<T?> GetFromJsonAsync<T>(string requestUri, CancellationToken cancellationToken = default);
    Task<HttpResponseMessage> PostAsJsonAsync<T>(string requestUri, T value, CancellationToken cancellationToken = default);
    Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent? content, CancellationToken cancellationToken = default);
    Task<HttpResponseMessage> PutAsJsonAsync<T>(string requestUri, T value, CancellationToken cancellationToken = default);
    Task<HttpResponseMessage> PutAsync(string requestUri, HttpContent? content, CancellationToken cancellationToken = default);
    Task<HttpResponseMessage> DeleteAsync(string requestUri, CancellationToken cancellationToken = default);
}

public abstract class BaseApiClient(HttpClient httpClient) : IApiClient
{
    protected HttpClient HttpClient { get; } = httpClient;

    public Task<HttpResponseMessage> GetAsync(string requestUri, CancellationToken cancellationToken = default) =>
        HttpClient.GetAsync(requestUri, cancellationToken);

    public Task<T?> GetFromJsonAsync<T>(string requestUri, CancellationToken cancellationToken = default) =>
        HttpClient.GetFromJsonAsync<T>(requestUri, cancellationToken);

    public Task<HttpResponseMessage> PostAsJsonAsync<T>(string requestUri, T value, CancellationToken cancellationToken = default) =>
        HttpClient.PostAsJsonAsync(requestUri, value, cancellationToken);

    public Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent? content, CancellationToken cancellationToken = default) =>
        HttpClient.PostAsync(requestUri, content, cancellationToken);

    public Task<HttpResponseMessage> PutAsJsonAsync<T>(string requestUri, T value, CancellationToken cancellationToken = default) =>
        HttpClient.PutAsJsonAsync(requestUri, value, cancellationToken);

    public Task<HttpResponseMessage> PutAsync(string requestUri, HttpContent? content, CancellationToken cancellationToken = default) =>
        HttpClient.PutAsync(requestUri, content, cancellationToken);

    public Task<HttpResponseMessage> DeleteAsync(string requestUri, CancellationToken cancellationToken = default) =>
        HttpClient.DeleteAsync(requestUri, cancellationToken);
}

public sealed class HttpApiClient(HttpClient httpClient) : BaseApiClient(httpClient) { }
