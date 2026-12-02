using MedicationSystem.DeviceSimulator.Simulation;
using MedicationSystem.Shared;

var builder = WebApplication.CreateBuilder(args);
var machineKey = builder.Configuration["Device:MachineKey"] ?? "local-device-key-change-me";
builder.Services.AddHttpClient();
builder.Services.AddSingleton<ISimulatorTransport, HttpSimulatorTransport>();
builder.Services.AddSingleton<CellMachine>();
builder.Services.AddSingleton<DeviceOperationGate>();
builder.Services.AddSingleton<FaultController>();
builder.Services.AddSingleton<CommandLedger>();
builder.Services.AddSingleton<SimulatorCommandQueue>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SimulatorCommandQueue>());
var app = builder.Build();
var machine = app.Services.GetRequiredService<CellMachine>();
var faults = app.Services.GetRequiredService<FaultController>();
var commandLedger = app.Services.GetRequiredService<CommandLedger>();
var transport = app.Services.GetRequiredService<ISimulatorTransport>();
var httpTimeoutMs = Math.Clamp(builder.Configuration.GetValue("Simulator:HttpTimeoutSeconds", 5), 1, 60) * 1000;

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "DeviceSimulator" }));
app.MapGet("/api/devices", () => Results.Ok(machine.ReadAll().GroupBy(x => x.DeviceId).OrderBy(x => x.Key)
    .Select(g => new { id = g.Key, cells = g.OrderBy(x => x.CellId).Select(c => new { id = c.CellId, state = c.State.ToString().ToUpperInvariant() }) })));
app.MapPost("/api/devices/{device:int}/cells/{cell:int}/open", async (int device, int cell, SimulatorCommandQueue queue) =>
    await queue.ExecuteManualAsync(device, () => Execute(() => machine.OpenAsync(device, cell))));
app.MapPost("/api/devices/{device:int}/cells/{cell:int}/close", async (int device, int cell, SimulatorCommandQueue queue) =>
    await queue.ExecuteManualAsync(device, () => Execute(() => machine.CloseAsync(device, cell))));
app.MapPost("/internal/commands", (DeviceCommand command, HttpRequest request, SimulatorCommandQueue queue) =>
{
    if (request.Headers["X-Device-Key"] != machineKey) return Results.Unauthorized();
    if (command.CommandId == Guid.Empty || command.DeviceId <= 0) return Results.BadRequest(new { error = "INVALID_COMMAND" });
    return queue.TryEnqueue(command)
        ? Results.Accepted(value: new { commandId = command.CommandId, status = "ACCEPTED" })
        : Results.StatusCode(StatusCodes.Status429TooManyRequests);
});
app.MapPost("/internal/commands/sync", async (DeviceCommand command, HttpRequest request) =>
{
    if (request.Headers["X-Device-Key"] != machineKey) return Results.Unauthorized();
    if (command.CommandId == Guid.Empty) return Results.BadRequest(new { error = "INVALID_COMMAND_ID" });
    var result = await commandLedger.ExecuteOnceAsync(command, () => ExecuteCommand(command));
    return result.Success ? Results.Ok(result) : Results.Conflict(result);
});
if (app.Environment.IsDevelopment())
    app.MapPost("/api/dev/faults/next", (FaultSetupRequest request) =>
    {
        if (!Enum.TryParse<FaultMode>(request.Mode, true, out var mode) || request.DelayMilliseconds is < 0 or > 30_000)
            return Results.BadRequest(new { error = "Укажите режим None, RejectNext, DropNextCallback или TimeoutNextCommand и задержку 0–30000 мс" });
        faults.Configure(new FaultRequest(mode, request.DelayMilliseconds));
        return Results.Ok(new { result = "SUCCESS", nextFault = mode.ToString(), request.DelayMilliseconds });
    });
app.MapGet("/", () => Results.Content("""
<!doctype html><html lang="ru"><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Эмулятор лекарства</title>
<style>body{font:16px system-ui;max-width:900px;margin:2rem auto;padding:0 1rem;background:#f5f7fa;color:#172033}table{width:100%;border-collapse:collapse;background:white}th,td{padding:.8rem;border-bottom:1px solid #ddd;text-align:left}button{margin:.15rem;padding:.4rem .65rem}</style>
<h1>Эмулятор устройства</h1><p>Сервер управляет разблокировкой. Здесь можно только вручную открыть или закрыть разрешённую ячейку.</p><div id="root">Загрузка…</div>
<section id="dev" hidden><h2>Development: имитация следующего отказа</h2><select id="fault"><option>None</option><option>RejectNext</option><option>DropNextCallback</option><option>TimeoutNextCommand</option></select><input id="delay" type="number" value="7000" min="0" max="30000"><button onclick="setFault()">Установить отказ</button></section>
<script>async function refresh(){let ds=await (await fetch('/api/devices')).json();document.querySelector('#root').innerHTML=ds.map(d=>`<h2>Устройство ${d.id}</h2><table><tr><th>Ячейка</th><th>Состояние</th><th>Действие</th></tr>${d.cells.map(c=>`<tr><td>${c.id}</td><td>${c.state}</td><td><button ${c.state!=='UNLOCKED'?'disabled':''} onclick="act(${d.id},${c.id},'open')">Открыть вручную</button><button ${c.state!=='OPENED'?'disabled':''} onclick="act(${d.id},${c.id},'close')">Закрыть вручную</button></td></tr>`).join('')}</table>`).join('')} async function act(d,c,a){let r=await fetch(`/api/devices/${d}/cells/${c}/${a}`,{method:'POST'});if(!r.ok){let x=await r.json();alert(x.error||'Команда отклонена')}await refresh()} async function setFault(){let r=await fetch('/api/dev/faults/next',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({mode:document.querySelector('#fault').value,delayMilliseconds:+document.querySelector('#delay').value})});if(!r.ok)alert('Не удалось установить отказ')} if(location.hostname==='localhost'||location.hostname==='127.0.0.1')document.querySelector('#dev').hidden=false; refresh();setInterval(refresh,2000)</script>
""", "text/html; charset=utf-8"));
app.Run();

async Task<IResult> Execute(Func<Task<MachineResult>> operation)
{
    var result = await operation();
    if (!result.Success)
        return result.Error is "DEVICE_NOT_FOUND" or "CELL_NOT_FOUND"
            ? Results.NotFound(new { error = result.Error })
            : Results.Conflict(new { error = result.Error });
    foreach (var transition in result.Transitions)
        if (!await transport.PublishTransitionAsync(transition)) return Results.StatusCode(StatusCodes.Status502BadGateway);
    return Results.Ok(new { result = "SUCCESS", transitions = result.Transitions });
}

async Task<DeviceCommandResult> ExecuteCommand(DeviceCommand command)
{
    var fault = faults.TakeNext();
    if (fault.Mode == FaultMode.RejectNext)
        return CommandResult(command, false, "DEVICE_REJECTED");
    if (fault.DelayMilliseconds > 0 && fault.Mode != FaultMode.TimeoutNextCommand)
        await Task.Delay(fault.DelayMilliseconds);
    var machineResult = command.Type switch
    {
        DeviceCommandType.Unlock => await machine.UnlockAsync(command.DeviceId, command.CellId, command.AllowSwitch),
        DeviceCommandType.Lock => await machine.LockAsync(command.DeviceId, command.CellId),
        DeviceCommandType.LockAll => await machine.LockAllAsync(command.DeviceId),
        _ => new MachineResult(false, "UNKNOWN_COMMAND", [])
    };
    if (!machineResult.Success) return CommandResult(command, false, machineResult.Error);
    if (fault.Mode == FaultMode.TimeoutNextCommand)
    {
        await Task.Delay(Math.Max(fault.DelayMilliseconds, httpTimeoutMs + 250));
        return CommandResult(command, false, "TIMEOUT");
    }
    if (fault.Mode == FaultMode.DropNextCallback) return CommandResult(command, false, "CALLBACK_UNCONFIRMED");
    foreach (var transition in machineResult.Transitions)
        if (!await transport.PublishTransitionAsync(transition)) return CommandResult(command, false, "CALLBACK_UNCONFIRMED");
    return CommandResult(command, true, null);
}

DeviceCommandResult CommandResult(DeviceCommand command, bool success, string? error) => new(command.CommandId, command.DeviceId,
    command.CellId, success, error, machine.ReadAll().Where(x => x.DeviceId == command.DeviceId).Select(x => new CellInfo(x.CellId, x.State, false)).ToArray());

sealed record FaultSetupRequest(string Mode, int DelayMilliseconds);
