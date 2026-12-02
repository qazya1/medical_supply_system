extern alias Client;

using System.Net;
using System.Net.Http.Json;
using MedicationSystem.Shared;
using ClientProgramMarker = Client::MedicationSystem.Client.ClientProgramMarker;
using ClientApi = Client::MedicationSystem.Client.Http.IApiClient;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MedicationSystem.Tests;

public sealed class ClientUiTests
{
    [Fact]
    public async Task DoctorPageShowsUnconfirmedDeviceStateAsWarning()
    {
        using var factory = new ClientFactory();
        using var client = factory.CreateClient();
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/?patientId=3"));
        Assert.Contains("Иван Врач Тест (Doctor)", page);
        Assert.Contains("Пациент", page);
        Assert.Contains("СОСТОЯНИЕ НЕ ПОДТВЕРЖДЕНО", page);
        Assert.Contains("bg-danger", page);
        Assert.Contains("Ячейка 9:", page);
    }

    private sealed class ClientFactory : WebApplicationFactory<ClientProgramMarker>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ClientApi>();
                services.AddSingleton<ClientApi, WarningApiClient>();
                services.Configure<RazorPagesOptions>(options => options.Conventions.ConfigureFilter(new AuthenticatedDoctorPageFilter()));
            });
        }
    }

    private sealed class AuthenticatedDoctorPageFilter : IAsyncPageFilter
    {
        public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

        public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
        {
            context.HttpContext.Session.SetString("name", "Иван Врач Тест");
            context.HttpContext.Session.SetString("role", "Doctor");
            context.HttpContext.Session.SetString("token", "test-only-session-marker");
            await next();
        }
    }

    private sealed class WarningApiClient : ClientApi
    {
        private static readonly PatientInfo Patient = new(3, "+70000000003", "Пётр", "Пациент", "Тест", 1, 2, [1, 3]);

        public Task<HttpResponseMessage> GetAsync(string requestUri, CancellationToken cancellationToken = default)
        {
            return requestUri switch
            {
            "/api/patients" => Ok(new Response<IReadOnlyList<PatientInfo>>(ResultCode.Success, [Patient])),
            "/api/patients/3/device-states" => Ok(new Response<IReadOnlyList<DeviceInfo>>(ResultCode.Success,
            [
                new DeviceInfo(1, [new CellInfo(1, CellState.Blocked, false)]),
                new DeviceInfo(3,
                [
                    new CellInfo(9, CellState.Blocked, true),
                    new CellInfo(10, CellState.Blocked, true),
                    new CellInfo(11, CellState.Blocked, true),
                    new CellInfo(12, CellState.Blocked, true)
                ])
            ])),
            "/api/nurses" => Ok(new Response<IReadOnlyList<NurseInfo>>(ResultCode.Success, [])),
            "/api/drugs" => Ok(new Response<IReadOnlyList<DrugInfo>>(ResultCode.Success, [])),
            "/api/patients/3/loading" or "/api/patients/3/yesterday" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            "/api/patients/3/schedule" => Ok(new Response<ScheduleData>(ResultCode.Success)),
            "/api/patients/3/statistics" => Ok(new Response<IReadOnlyList<ArchiveInfo>>(ResultCode.Success, [])),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))
            };
        }

        public Task<T?> GetFromJsonAsync<T>(string requestUri, CancellationToken cancellationToken = default) =>
            Task.FromResult<T?>(requestUri == "/api/patients/3/assignable-devices" ? (T)(object)new[] { 1, 3 } : default);

        public Task<HttpResponseMessage> PostAsJsonAsync<T>(string requestUri, T value, CancellationToken cancellationToken = default)
        {
            if (requestUri == "/api/auth/login")
            {
                var auth = new AuthData(1, "Иван Врач Тест", UserRole.Doctor, "test-access-token", "test-refresh-token");
                return Task.FromResult(Json(new Response<AuthData>(ResultCode.Success, auth)));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }

        public Task<HttpResponseMessage> PostAsync(string requestUri, HttpContent? content, CancellationToken cancellationToken = default) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        public Task<HttpResponseMessage> PutAsJsonAsync<T>(string requestUri, T value, CancellationToken cancellationToken = default) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        public Task<HttpResponseMessage> PutAsync(string requestUri, HttpContent? content, CancellationToken cancellationToken = default) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        public Task<HttpResponseMessage> DeleteAsync(string requestUri, CancellationToken cancellationToken = default) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };
        private static Task<HttpResponseMessage> Ok<T>(T value) => Task.FromResult(Json(value));
    }
}
