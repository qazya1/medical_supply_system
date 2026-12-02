extern alias Simulator;

using System.Net;
using System.Text;
using MedicationSystem.Shared;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using HttpSimulatorTransport = Simulator::MedicationSystem.DeviceSimulator.Simulation.HttpSimulatorTransport;
using CellTransition = Simulator::MedicationSystem.DeviceSimulator.Simulation.CellTransition;
using SimulatorCommandQueue = Simulator::MedicationSystem.DeviceSimulator.Simulation.SimulatorCommandQueue;
using SimulatorCellMachine = Simulator::MedicationSystem.DeviceSimulator.Simulation.CellMachine;
using SimulatorFaultController = Simulator::MedicationSystem.DeviceSimulator.Simulation.FaultController;
using SimulatorFaultMode = Simulator::MedicationSystem.DeviceSimulator.Simulation.FaultMode;
using SimulatorFaultRequest = Simulator::MedicationSystem.DeviceSimulator.Simulation.FaultRequest;
using SimulatorCommandLedger = Simulator::MedicationSystem.DeviceSimulator.Simulation.CommandLedger;
using SimulatorOperationGate = Simulator::MedicationSystem.DeviceSimulator.Simulation.DeviceOperationGate;
using ISimulatorTransport = Simulator::MedicationSystem.DeviceSimulator.Simulation.ISimulatorTransport;

namespace MedicationSystem.Tests;

public sealed class SimulatorTransportTests
{
    [Fact]
    public async Task HttpTransportRetriesPhysicalEventWithSameIdAndDevelopmentTime()
    {
        var handler = new RecordingHandler();
        var factory = new SingleClientFactory(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServerUrl"] = "http://server.test/",
            ["Device:MachineKey"] = "machine-test-key"
        }).Build();
        var environment = new TestHostEnvironment { EnvironmentName = Environments.Development };
        var transport = new HttpSimulatorTransport(factory, configuration, environment);

        var occurredAt = new DateTimeOffset(2026, 12, 2, 10, 15, 0, TimeSpan.Zero);
        handler.Responses.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"{{\"occurredAt\":\"{occurredAt:O}\"}}", Encoding.UTF8, "application/json")
        });
        handler.Responses.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        handler.Responses.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.OK));

        var sent = await transport.PublishTransitionAsync(new CellTransition(1, 1, CellState.Opened));

        Assert.True(sent);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("/api/dev/time/now", handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("/api/device/1/cells/1/state", handler.Requests[1].RequestUri!.AbsolutePath);
        Assert.Equal("machine-test-key", handler.Requests[0].Headers["X-Device-Key"].Single());
        var postedEvent = System.Text.Json.JsonDocument.Parse(handler.Requests[1].Body!);
        var retriedEvent = System.Text.Json.JsonDocument.Parse(handler.Requests[2].Body!);
        Assert.Equal(occurredAt, postedEvent.RootElement.GetProperty("occurredAt").GetDateTimeOffset());
        Assert.Equal((int)CellState.Opened, postedEvent.RootElement.GetProperty("state").GetInt32());
        Assert.Equal(postedEvent.RootElement.GetProperty("eventId").GetGuid(),
            retriedEvent.RootElement.GetProperty("eventId").GetGuid());
    }

    [Fact]
    public async Task HttpTransportPostsCommandResultsToServerCallbackEndpoint()
    {
        var handler = new RecordingHandler();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServerUrl"] = "http://server.test",
            ["Device:MachineKey"] = "machine-test-key"
        }).Build();
        var transport = new HttpSimulatorTransport(new SingleClientFactory(handler), configuration,
            new TestHostEnvironment { EnvironmentName = Environments.Production });
        handler.Responses.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var result = new DeviceCommandResult(Guid.NewGuid(), 1, 1, true, null, [], DateTimeOffset.UtcNow);

        Assert.True(await transport.PublishCommandResultAsync(result));
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/api/device-events/command-result", request.RequestUri!.AbsolutePath);
        Assert.Equal("machine-test-key", request.Headers["X-Device-Key"].Single());
    }

    [Theory]
    [InlineData("DropNextCallback")]
    [InlineData("TimeoutNextCommand")]
    public async Task LostCallbackAndTimeoutFaultsLeavePhysicalTransitionUnconfirmed(string modeName)
    {
        var machine = new SimulatorCellMachine(deviceCount: 1, cellsPerDevice: 1);
        var faults = new SimulatorFaultController();
        Assert.True(Enum.TryParse<SimulatorFaultMode>(modeName, out var mode));
        faults.Configure(new SimulatorFaultRequest(mode));
        var transport = new RecordingSimulatorTransport();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Simulator:CommandTimeoutSeconds"] = "1"
        }).Build();
        var queue = new SimulatorCommandQueue(machine, faults, new SimulatorCommandLedger(), new SimulatorOperationGate(),
            transport, configuration, Microsoft.Extensions.Logging.Abstractions.NullLogger<SimulatorCommandQueue>.Instance);
        var command = new DeviceCommand(Guid.NewGuid(), 1, 1, DeviceCommandType.Unlock);

        await queue.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(queue.TryEnqueue(command));
            await WaitForCellState(machine, CellState.Unlocked, TimeSpan.FromSeconds(2));
            if (mode == SimulatorFaultMode.TimeoutNextCommand)
                await Task.Delay(TimeSpan.FromMilliseconds(1500));

            Assert.Equal(CellState.Unlocked, Assert.Single(machine.ReadAll()).State);
            Assert.Empty(transport.Transitions);
            Assert.Empty(transport.CommandResults);
        }
        finally
        {
            await queue.StopAsync(CancellationToken.None);
        }
    }

    private static async Task WaitForCellState(SimulatorCellMachine machine, CellState expected, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (machine.ReadAll().Single().State == expected) return;
            await Task.Delay(10);
        }
        Assert.Fail($"Simulator cell did not reach {expected} before timeout.");
    }

    private sealed class RecordingSimulatorTransport : ISimulatorTransport
    {
        public List<CellTransition> Transitions { get; } = [];
        public List<DeviceCommandResult> CommandResults { get; } = [];

        public Task<bool> PublishTransitionAsync(CellTransition transition, CancellationToken cancellationToken = default)
        {
            Transitions.Add(transition);
            return Task.FromResult(true);
        }

        public Task<bool> PublishCommandResultAsync(DeviceCommandResult result, CancellationToken cancellationToken = default)
        {
            CommandResults.Add(result);
            return Task.FromResult(true);
        }

        public Task<DateTimeOffset> GetEventTimeAsync(bool useDevelopmentClock, CancellationToken cancellationToken = default) =>
            Task.FromResult(DateTimeOffset.UtcNow);
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        public Queue<Func<HttpRequestMessage, HttpResponseMessage>> Responses { get; } = new();
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(request.Method, request.RequestUri, request.Headers.ToDictionary(
                x => x.Key, x => x.Value.ToArray(), StringComparer.OrdinalIgnoreCase), body));
            return Responses.Dequeue()(request);
        }
    }

    private sealed record CapturedRequest(HttpMethod Method, Uri? RequestUri, Dictionary<string, string[]> Headers, string? Body);

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "MedicationSystem.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
