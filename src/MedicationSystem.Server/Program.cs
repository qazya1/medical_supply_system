using System.Security.Claims;
using System.Text;
using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Scheduling;
using MedicationSystem.Server.Devices;
using MedicationSystem.Server.Messaging;
using MedicationSystem.Server.Managers;
using MedicationSystem.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("MedicationSystem") ?? "Data Source=medications.db";
var signingKey = builder.Configuration["Jwt:SigningKey"] ?? "LOCAL-DEVELOPMENT-ONLY-change-this-key-123456789";
var timeZone = ResolveTimeZone(builder.Configuration["TimeZone:Id"]);
if (!builder.Environment.IsDevelopment() && (string.IsNullOrWhiteSpace(builder.Configuration["Jwt:SigningKey"]) || Encoding.UTF8.GetByteCount(signingKey) < 32)) throw new InvalidOperationException("Configure a JWT signing key of at least 32 bytes outside Development.");
if (!builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(builder.Configuration["Device:MachineKey"])) throw new InvalidOperationException("Configure Device:MachineKey outside Development.");
builder.Services.AddDbContext<MedicalDbContext>(o => o.UseSqlite(connection));
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton(new DemoTimeProvider(timeZone));
    builder.Services.AddSingleton<TimeProvider>(sp => sp.GetRequiredService<DemoTimeProvider>());
}
else builder.Services.AddSingleton<TimeProvider>(new ConfiguredTimeProvider(timeZone));
builder.Services.AddHostedService<DailyTaskGenerator>();
builder.Services.AddHttpClient<IRealDeviceConnector, HttpDeviceConnector>();
builder.Services.AddScoped<INotificationQueue, SqlNotificationQueue>();
builder.Services.AddScoped<INotificationSender, HttpNotificationSender>();
builder.Services.AddScoped<UsersRepository>();
builder.Services.AddScoped(sp => new AuthenticationManager(sp.GetRequiredService<UsersRepository>(), signingKey, builder.Configuration));
builder.Services.AddScoped<PatientsManager>();
builder.Services.AddScoped<NursesManager>();
builder.Services.AddScoped<DrugsManager>();
builder.Services.AddScoped<DevicesManager>();
builder.Services.AddScoped<ScheduleManager>();
builder.Services.AddScoped<ReportsManager>();
builder.Services.AddScoped<NotificationsManager>();
builder.Services.AddScoped<DailyTasksManager>();
builder.Services.AddScoped<LoadingOperationsManager>();
builder.Services.AddScoped<AccessOperationsManager>();
builder.Services.AddScoped<DeviceEventsManager>();
builder.Services.AddSingleton<OperationCoordinator>();
builder.Services.AddSingleton<DeviceEventDeduplicator>();
builder.Services.AddSingleton<PendingCommandRegistry>();
builder.Services.AddSingleton<DeviceCommandSubmissionQueue>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DeviceCommandSubmissionQueue>());
builder.Services.AddHostedService<PendingCommandTimeoutService>();
builder.Services.AddScoped<DeviceCommandResultProcessor>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.TokenValidationParameters = new TokenValidationParameters { ValidateIssuer = true, ValidIssuer = "MedicationSystem", ValidateAudience = true, ValidAudience = "MedicationSystem.Client", ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30), NameClaimType = ClaimTypes.NameIdentifier, RoleClaimType = ClaimTypes.Role };
});
builder.Services.AddAuthorization();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApi();
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://127.0.0.1:5101", "http://localhost:5101", "http://127.0.0.1:5102", "http://localhost:5102").AllowAnyHeader().AllowAnyMethod()));
var app = builder.Build();
app.UseCors(); app.UseAuthentication(); app.UseAuthorization();
if (app.Environment.IsDevelopment()) app.MapOpenApi();

// Safe repeatable development bootstrap; the first start seeds demo accounts and data.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
    await db.Database.MigrateAsync();
    if (app.Environment.IsDevelopment() && builder.Configuration.GetValue("Seed:Enabled", false) && !await db.Users.AnyAsync())
    {
        var doctor = SeedUser<Doctor>("+70000000001", "Иван", "Врач", "Тест", "doctor123");
        var nurse = SeedUser<Nurse>("+70000000002", "Анна", "Медсестра", "Тест", "nurse123");
        var patient = SeedUser<Patient>("+70000000003", "Пётр", "Пациент", "Тест", "patient123");
        patient.Doctor = doctor; patient.Nurse = nurse;
        db.Users.AddRange(doctor, nurse, patient);
        await db.SaveChangesAsync();
        var demoDevices = new List<Device>();
        foreach (var deviceNumber in Enumerable.Range(1, 3))
        {
            var device = new Device(); device.Cells.AddRange(Enumerable.Range(1, 4).Select(_ => new Cell())); demoDevices.Add(device); db.Devices.Add(device);
        }
        var demoDrugs = new[] { new Drug { Name = "Препарат А" }, new Drug { Name = "Препарат Б" } };
        db.Drugs.AddRange(demoDrugs);
        await db.SaveChangesAsync();
        var loadingDevice = demoDevices.Single(d => d.Id == 3);
        patient.Devices.Add(loadingDevice);
        var loadingCells = loadingDevice.Cells.OrderBy(c => c.Id).Take(2).ToArray();
        db.Schedules.Add(new Schedule
        {
            PatientId = patient.Id,
            LoadingTime = new TimeOnly(15, 00),
            Units =
            [
                new ScheduleUnit { DrugId = demoDrugs[0].Id, Dose = 1, DeviceId = loadingDevice.Id, CellId = loadingCells[0].Id, PlannedTime = new TimeOnly(15, 5) },
                new ScheduleUnit { DrugId = demoDrugs[1].Id, Dose = 1, DeviceId = loadingDevice.Id, CellId = loadingCells[1].Id, PlannedTime = new TimeOnly(15, 10) }
            ]
        });
        await db.SaveChangesAsync();
        patient.Devices.Add(demoDevices.Where(d => d.Id != loadingDevice.Id).OrderBy(d => d.Id).First());
        var secondDoctor = SeedUser<Doctor>("+70000000004", "Мария", "Врач", "Тест", "doctor456");
        var secondNurse = SeedUser<Nurse>("+70000000005", "Ольга", "Медсестра", "Тест", "nurse456");
        var secondPatient = SeedUser<Patient>("+70000000006", "Сергей", "Пациент", "Тест", "patient456");
        secondPatient.Doctor = secondDoctor; secondPatient.Nurse = secondNurse;
        db.Users.AddRange(secondDoctor, secondNurse, secondPatient);
        await db.SaveChangesAsync();
    }
    if (app.Environment.IsDevelopment() && builder.Configuration.GetValue("Seed:Enabled", false))
    {
        var demoDoctorPhone = NormalizePhone("+70000000001");
        var demoNursePhone = NormalizePhone("+70000000002");
        var demoPatientPhone = NormalizePhone("+70000000003");
        var demoDoctor = await db.Users.OfType<Doctor>().SingleOrDefaultAsync(x => x.Phone == demoDoctorPhone);
        var demoNurse = await db.Users.OfType<Nurse>().SingleOrDefaultAsync(x => x.Phone == demoNursePhone);
        if (demoDoctor is null)
        {
            demoDoctor = SeedUser<Doctor>("+70000000001", "Иван", "Врач", "Тест", "doctor123");
            db.Users.Add(demoDoctor);
        }
        if (demoNurse is null)
        {
            demoNurse = SeedUser<Nurse>("+70000000002", "Анна", "Медсестра", "Тест", "nurse123");
            db.Users.Add(demoNurse);
        }
        await db.SaveChangesAsync();

        var demoPatient = await db.Patients.SingleOrDefaultAsync(x => x.Phone == demoPatientPhone);
        if (demoPatient is null)
        {
            demoPatient = SeedUser<Patient>("+70000000003", "Пётр", "Пациент", "Тест", "patient123");
            demoPatient.Doctor = demoDoctor;
            demoPatient.Nurse = demoNurse;
            db.Patients.Add(demoPatient);
            await db.SaveChangesAsync();
        }

        var secondDoctorPhone = NormalizePhone("+70000000004");
        var secondNursePhone = NormalizePhone("+70000000005");
        var secondPatientPhone = NormalizePhone("+70000000006");
        var secondDoctor = await db.Users.OfType<Doctor>().SingleOrDefaultAsync(x => x.Phone == secondDoctorPhone);
        var secondNurse = await db.Users.OfType<Nurse>().SingleOrDefaultAsync(x => x.Phone == secondNursePhone);
        if (secondDoctor is null)
        {
            secondDoctor = SeedUser<Doctor>("+70000000004", "Мария", "Врач", "Тест", "doctor456");
            db.Users.Add(secondDoctor);
        }
        if (secondNurse is null)
        {
            secondNurse = SeedUser<Nurse>("+70000000005", "Ольга", "Медсестра", "Тест", "nurse456");
            db.Users.Add(secondNurse);
        }
        var secondPatient = await db.Patients.SingleOrDefaultAsync(x => x.Phone == secondPatientPhone);
        if (secondPatient is null)
        {
            secondPatient = SeedUser<Patient>("+70000000006", "Сергей", "Пациент", "Тест", "patient456");
            secondPatient.Doctor = secondDoctor;
            secondPatient.Nurse = secondNurse;
            db.Patients.Add(secondPatient);
        }
        await db.SaveChangesAsync();

        demoPatient = await db.Patients.Include(x => x.Devices)
            .SingleOrDefaultAsync(x => x.Phone == demoPatientPhone);
        if (demoPatient is not null && demoPatient.Devices.Count < 2)
        {
            var candidates = await db.Devices.Where(d => d.PatientId == null)
                .Include(d => d.Cells).OrderBy(d => d.Id).ToListAsync();
            var available = candidates.FirstOrDefault(d => d.Cells.All(c => c.State == CellState.Blocked && c.Mode == AccessMode.None && !c.IsStateUnconfirmed));
            if (available is not null)
            {
                demoPatient.Devices.Add(available);
                await db.SaveChangesAsync();
            }
        }
    }
}

if (app.Environment.IsDevelopment() && builder.Configuration.GetValue("Seed:Only", false))
{
    app.Logger.LogInformation("Development database migrations and demo seed completed; exiting without starting HTTP services.");
    return;
}

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "MedicationSystem.Server" }));
app.MapPost("/api/auth/login", async (LoginRequest request, AuthenticationManager authentication) =>
{
    var auth = await authentication.LoginAsync(request);
    return auth is null ? Results.Unauthorized() : Results.Ok(new Response<AuthData>(ResultCode.Success, auth));
});
app.MapPost("/api/auth/refresh", async (RefreshRequest request, AuthenticationManager authentication) =>
{
    var auth = await authentication.RefreshAsync(request);
    return auth is null ? Results.Unauthorized() : Results.Ok(new Response<AuthData>(ResultCode.Success, auth));
});

app.MapGet("/api/patients", async (ClaimsPrincipal p, PatientsManager patients) =>
{
    if (!int.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)) return Results.Unauthorized();
    var role = Enum.TryParse<UserRole>(p.FindFirstValue(ClaimTypes.Role), out var parsed) ? parsed : UserRole.Patient;
    var items = await patients.GetVisibleAsync(uid, role);
    return Results.Ok(new Response<IReadOnlyList<PatientInfo>>(ResultCode.Success, items));
}).RequireAuthorization();

app.MapGet("/api/patients/{id:int}", async (int id, ClaimsPrincipal p, MedicalDbContext db, PatientsManager patients) =>
{
    if (!await CanAccessPatient(p, id, db)) return Results.Forbid();
    var patient = await patients.GetInfoAsync(id);
    return patient is null ? Results.NotFound() : Results.Ok(new Response<PatientInfo>(ResultCode.Success, patient));
}).RequireAuthorization();

app.MapPost("/api/patients", async (PatientCreateRequest request, ClaimsPrincipal p, PatientsManager patients) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor))) return Results.Forbid();
    var result = await patients.RegisterAsync(int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!), request);
    return result.Code switch
    {
        ResultCode.IncorrectData => Results.BadRequest(new Response<PatientInfo>(result.Code)),
        ResultCode.Conflict => Results.Conflict(new Response<PatientInfo>(result.Code, Message: result.Message)),
        _ => Results.Ok(new Response<PatientInfo>(ResultCode.Success, result.Data))
    };
}).RequireAuthorization();

app.MapGet("/api/nurses", async (ClaimsPrincipal p, NursesManager nurses) => p.IsInRole(nameof(UserRole.Doctor)) ? Results.Ok(new Response<IReadOnlyList<NurseInfo>>(ResultCode.Success, await nurses.GetAllAsync())) : Results.Forbid()).RequireAuthorization();
app.MapGet("/api/drugs", async (DrugsManager drugs) => Results.Ok(new Response<IReadOnlyList<DrugInfo>>(ResultCode.Success, await drugs.GetAllAsync()))).RequireAuthorization();
app.MapGet("/api/patients/{id:int}/device-states", async (int id, ClaimsPrincipal p, MedicalDbContext db, DevicesManager devicesManager) =>
{
    if (!await CanAccessPatient(p, id, db)) return Results.Forbid();
    return Results.Ok(new Response<IReadOnlyList<DeviceInfo>>(ResultCode.Success, await devicesManager.GetStatesAsync(id)));
}).RequireAuthorization();

app.MapGet("/api/patients/{id:int}/assignable-devices", async (int id, ClaimsPrincipal p, MedicalDbContext db, DevicesManager devices) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    return Results.Ok(await devices.GetAssignableAsync(id));
}).RequireAuthorization();
app.MapPut("/api/patients/{id:int}/devices", async (int id, int[] deviceIds, ClaimsPrincipal p, MedicalDbContext db, DevicesManager devices) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await devices.ReplaceAsync(id, deviceIds);
    if (result.Code == ResultCode.DayTransitionPending) return Results.Conflict(new { result = "DAY_TRANSITION_PENDING" });
    if (result.Code == ResultCode.IncorrectData) return Results.BadRequest(new { result = "INCORRECT_DATA" });
    if (result.Code == ResultCode.Conflict) return Results.Conflict(new { result = result.ErrorCode });
    return Results.Ok(new { result = "SUCCESS" });
}).RequireAuthorization();

app.MapPut("/api/patients/{id:int}/nurse", async (int id, int nurseId, ClaimsPrincipal p, MedicalDbContext db, NursesManager nurses) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await nurses.AssignAsync(id, nurseId);
    return result.Code == ResultCode.NotFound ? Results.NotFound() : Results.Ok(new { result = "SUCCESS" });
}).RequireAuthorization();

app.MapGet("/api/patients/{id:int}/schedule", async (int id, ClaimsPrincipal p, MedicalDbContext db, ScheduleManager schedules) =>
{
    if (!await CanAccessPatient(p, id, db)) return Results.Forbid();
    return Results.Ok(new Response<ScheduleData>(ResultCode.Success, await schedules.GetAsync(id)));
}).RequireAuthorization();
app.MapPut("/api/patients/{id:int}/schedule", async (int id, ScheduleData data, ClaimsPrincipal p, MedicalDbContext db, ScheduleManager schedules) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await schedules.SaveAsync(id, data);
    if (result.Code == ResultCode.DayTransitionPending) return Results.Conflict(new { result = "DAY_TRANSITION_PENDING" });
    if (result.Code == ResultCode.IncorrectData) return Results.BadRequest(new { result = "INCORRECT_DATA", message = result.Message });
    return Results.Ok(new { result = "SUCCESS", note = "Шаблон применяется при следующем формировании задач" });
}).RequireAuthorization();
app.MapDelete("/api/patients/{id:int}/schedule", async (int id, ClaimsPrincipal p, MedicalDbContext db, ScheduleManager schedules) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await schedules.DeleteAsync(id);
    if (result.Code == ResultCode.DayTransitionPending) return Results.Conflict(new { result = "DAY_TRANSITION_PENDING" });
    return Results.Ok(new { result = "SUCCESS" });
}).RequireAuthorization();

app.MapGet("/api/patients/{id:int}/loading", async (int id, ClaimsPrincipal p, MedicalDbContext db, DailyTasksManager dailyTasks) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) && !p.IsInRole(nameof(UserRole.Nurse))) return Results.Forbid();
    if (!await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await dailyTasks.GetLoadingAsync(id);
    return Results.Ok(new Response<LoadingInfo>(result.Code, result.Data));
}).RequireAuthorization();

app.MapPost("/api/patients/{id:int}/loading/unlock", async (int id, UnlockRequest request, ClaimsPrincipal p, MedicalDbContext db, LoadingOperationsManager loading) =>
{
    if ((!p.IsInRole(nameof(UserRole.Doctor)) && !p.IsInRole(nameof(UserRole.Nurse))) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await loading.RequestUnlockAsync(id, int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!), request);
    if (result.Code == ResultCode.NotFound) return Results.NotFound();
    if (result.Code == ResultCode.Conflict && result.Message == "SERVICE_UNAVAILABLE")
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    if (result.Code != ResultCode.Success)
    {
        return Results.Conflict(new Response<CommandAccepted>(result.Code, Message: result.Message));
    }
    return Results.Accepted(value: new Response<CommandAccepted>(ResultCode.Success, result.Data));
}).RequireAuthorization();

app.MapPost("/api/patients/{id:int}/loading/complete", async (int id, ClaimsPrincipal p, MedicalDbContext db, LoadingOperationsManager loading) =>
{
    if ((!p.IsInRole(nameof(UserRole.Doctor)) && !p.IsInRole(nameof(UserRole.Nurse))) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await loading.CompleteAsync(id, int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!));
    if (result.Code == ResultCode.NotFound) return Results.NotFound();
    if (result.Code == ResultCode.CellBusy) return Results.Conflict(new { result = result.ErrorCode });
    if (result.Code == ResultCode.Conflict && result.ErrorCode == "SERVICE_UNAVAILABLE")
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    if (result.Code == ResultCode.Conflict) return Results.Conflict(new { result = result.ErrorCode });
    if (result.Message == "ALREADY_COMPLETED") return Results.Ok(new { result = "SUCCESS", alreadyCompleted = true });
    return Results.Accepted(value: new { result = "ACCEPTED", result.Data!.OperationId, result.Data.CommandIds });
}).RequireAuthorization();

app.MapGet("/api/intakes/available", async (ClaimsPrincipal p, DailyTasksManager dailyTasks) =>
{
    if (!p.IsInRole(nameof(UserRole.Patient))) return Results.Forbid();
    var id = int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var list = await dailyTasks.GetAvailableIntakesAsync(id);
    return Results.Ok(new Response<IReadOnlyList<ScheduleTaskInfo>>(ResultCode.Success, list));
}).RequireAuthorization();

app.MapPost("/api/intakes/{taskId:int}/unlock", async (int taskId, UnlockRequest request, ClaimsPrincipal p, AccessOperationsManager access) =>
{
    if (!p.IsInRole(nameof(UserRole.Patient))) return Results.Forbid();
    var id = int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var result = await access.RequestIntakeUnlockAsync(id, taskId, request);
    if (result.Code == ResultCode.NotFound) return Results.NotFound();
    if (result.Code == ResultCode.Conflict && result.Message == "SERVICE_UNAVAILABLE")
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    if (result.Code != ResultCode.Success) return Results.Conflict(new { result = result.Message });
    return Results.Accepted(value: new Response<CommandAccepted>(ResultCode.Success, result.Data));
}).RequireAuthorization();

app.MapPost("/api/patients/{id:int}/direct-unlock", async (int id, UnlockRequest request, ClaimsPrincipal p, MedicalDbContext db, AccessOperationsManager access) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var doctorId = int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var result = await access.RequestDirectUnlockAsync(id, doctorId, request);
    if (result.Code == ResultCode.NotFound) return Results.NotFound();
    if (result.Code == ResultCode.Conflict && result.Message == "SERVICE_UNAVAILABLE")
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    if (result.Code != ResultCode.Success) return Results.Conflict(new { result = result.Message });
    return Results.Accepted(value: new Response<CommandAccepted>(ResultCode.Success, result.Data));
}).RequireAuthorization();

app.MapGet("/api/patients/{id:int}/yesterday", async (int id, ClaimsPrincipal p, MedicalDbContext db, ReportsManager reports) =>
{
    if ((!p.IsInRole(nameof(UserRole.Doctor)) && !p.IsInRole(nameof(UserRole.Nurse))) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await reports.GetYesterdayAsync(id);
    if (result.Code == ResultCode.NotLoaded) return Results.Conflict(new Response<YesterdayIntakes>(ResultCode.NotLoaded));
    return Results.Ok(new Response<YesterdayIntakes>(ResultCode.Success, result.Data, result.Message));
}).RequireAuthorization();

app.MapPost("/api/patients/{id:int}/yesterday/confirm", async (int id, YesterdayReportRequest request, ClaimsPrincipal p, MedicalDbContext db, ReportsManager reports) =>
{
    if ((!p.IsInRole(nameof(UserRole.Doctor)) && !p.IsInRole(nameof(UserRole.Nurse))) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var result = await reports.ConfirmYesterdayAsync(id, request);
    if (result.Code == ResultCode.Conflict) return Results.Conflict(new { result = result.Message });
    if (result.Code == ResultCode.IncorrectData) return Results.BadRequest(new { result = result.Message });
    return Results.Ok(new { result = "SUCCESS", count = result.Data });
}).RequireAuthorization();

app.MapGet("/api/patients/{id:int}/statistics", async (int id, ClaimsPrincipal p, MedicalDbContext db, ReportsManager reports) =>
{
    if (!p.IsInRole(nameof(UserRole.Doctor)) || !await CanAccessPatient(p, id, db)) return Results.Forbid();
    var data = await reports.GetStatisticsAsync(id);
    return Results.Ok(new Response<IReadOnlyList<ArchiveInfo>>(ResultCode.Success, data));
}).RequireAuthorization();

app.MapGet("/api/notifications", async (ClaimsPrincipal p, NotificationsManager notifications) =>
{
    var id = int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var pending = await notifications.GetPendingAsync(id);
    return Results.Ok(new Response<IReadOnlyList<NotificationData>>(ResultCode.Success, pending));
}).RequireAuthorization();
app.MapPost("/api/notifications/ack", async (Guid[] eventIds, ClaimsPrincipal p, NotificationsManager notifications) =>
{
    var id = int.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);
    var count = await notifications.AcknowledgeAsync(id, eventIds);
    return Results.Ok(new { result = "SUCCESS", acknowledged = count });
}).RequireAuthorization();

app.MapPost("/api/device-events/command-result", async (DeviceCommandResult result, HttpRequest req, DeviceCommandResultProcessor processor) =>
{
    var key = builder.Configuration["Device:MachineKey"] ?? "local-device-key-change-me";
    if (req.Headers["X-Device-Key"] != key) return Results.Unauthorized();
    if (result.CommandId == Guid.Empty) return Results.BadRequest(new { result = "INVALID_COMMAND_ID" });
    var acceptance = await processor.ProcessAsync(result, req.HttpContext.RequestAborted);
    return acceptance.Disposition switch
    {
        CommandResultDisposition.Accepted => Results.Ok(new { result = "SUCCESS" }),
        CommandResultDisposition.Duplicate => Results.Ok(new { result = "SUCCESS", duplicate = true }),
        CommandResultDisposition.Mismatched => Results.Conflict(new { result = "COMMAND_RESULT_MISMATCH" }),
        _ => Results.NotFound(new { result = "UNKNOWN_COMMAND" })
    };
});

if (app.Environment.IsDevelopment())
{
    app.MapGet("/api/dev/time/now", (HttpRequest req, TimeProvider clock) =>
    {
        if (req.Headers["X-Device-Key"] != (builder.Configuration["Device:MachineKey"] ?? "local-device-key-change-me")) return Results.Unauthorized();
        return Results.Ok(new { occurredAt = clock.GetLocalNow() });
    });
    app.MapPost("/api/dev/time/advance", (DemoClockRequest request, HttpRequest req, DemoTimeProvider clock) =>
    {
        if (req.Headers["X-Device-Key"] != (builder.Configuration["Device:MachineKey"] ?? "local-device-key-change-me")) return Results.Unauthorized();
        if (request.Minutes <= 0 || request.Minutes > 10080) return Results.BadRequest(new { result = "INVALID_MINUTES" });
        clock.Advance(TimeSpan.FromMinutes(request.Minutes)); return Results.Ok(new { now = clock.GetLocalNow() });
    });
    app.MapPost("/api/dev/time/reset", (HttpRequest req, DemoTimeProvider clock) =>
    {
        if (req.Headers["X-Device-Key"] != (builder.Configuration["Device:MachineKey"] ?? "local-device-key-change-me")) return Results.Unauthorized();
        clock.Reset(); return Results.Ok(new { now = clock.GetLocalNow() });
    });
}

app.MapPost("/api/device/{deviceId:int}/cells/{cellId:int}/state", async (int deviceId, int cellId, [FromBody] CellStateChangedEvent stateEvent, HttpRequest req, DeviceEventsManager deviceEvents) =>
{
    var key = builder.Configuration["Device:MachineKey"] ?? "local-device-key-change-me";
    if (req.Headers["X-Device-Key"] != key) return Results.Unauthorized();
    var outcome = await deviceEvents.ProcessStateChangedAsync(deviceId, cellId, stateEvent);
    return outcome.Kind switch
    {
        DeviceEventOutcomeKind.InvalidEvent => Results.BadRequest(new { result = "INCORRECT_EVENT" }),
        DeviceEventOutcomeKind.NotFound => Results.NotFound(),
        DeviceEventOutcomeKind.TransitionPending => Results.Conflict(new { result = "DAY_TRANSITION_PENDING" }),
        DeviceEventOutcomeKind.Duplicate => Results.Ok(new { result = "SUCCESS", duplicate = true }),
        DeviceEventOutcomeKind.EventConflict => Results.Conflict(new { result = "EVENT_ID_CONFLICT" }),
        DeviceEventOutcomeKind.InvalidTransition => Results.Conflict(new { result = "INVALID_STATE_TRANSITION", previous = outcome.PreviousState, state = outcome.State }),
        _ => Results.Ok(new { result = "SUCCESS", state = outcome.State })
    };
});
app.Run();

static string NormalizePhone(string phone) => UserCredentials.NormalizePhone(phone);
static TimeZoneInfo ResolveTimeZone(string? id)
{
    if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Local;
    try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
    catch (TimeZoneNotFoundException ex) { throw new InvalidOperationException($"Configured timezone '{id}' was not found.", ex); }
    catch (InvalidTimeZoneException ex) { throw new InvalidOperationException($"Configured timezone '{id}' is invalid.", ex); }
}
static T SeedUser<T>(string phone, string first, string last, string? patronymic, string password) where T : User, new()
    => UserCredentials.Create<T>(phone, first, last, patronymic, password);
static async Task<bool> CanAccessPatient(ClaimsPrincipal p, int patientId, MedicalDbContext db)
{
    if (!int.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var uid)) return false;
    var patient = await db.Users.OfType<Patient>().SingleOrDefaultAsync(x => x.Id == patientId);
    return patient != null && (p.IsInRole(nameof(UserRole.Doctor)) && patient.DoctorId == uid || p.IsInRole(nameof(UserRole.Nurse)) && patient.NurseId == uid || p.IsInRole(nameof(UserRole.Patient)) && patient.Id == uid);
}

public partial class Program { }
