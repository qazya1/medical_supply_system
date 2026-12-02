using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Devices;
using MedicationSystem.Server.Scheduling;
using MedicationSystem.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;

namespace MedicationSystem.Tests;

public sealed class HttpApiTests
{
    [Fact]
    public async Task DevelopmentSeedHasTwoUsersPerRoleAndDeviceCoverage()
    {
        using var factory = new ServerFactory();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();

        Assert.Equal(2, await db.Users.OfType<Doctor>().CountAsync());
        Assert.Equal(2, await db.Users.OfType<Nurse>().CountAsync());
        Assert.Equal(2, await db.Patients.CountAsync());
        Assert.Equal(3, await db.Devices.CountAsync());
        Assert.Equal(2, await db.Devices.CountAsync(d => d.PatientId == 3));
        Assert.Equal(1, await db.Devices.CountAsync(d => d.PatientId == null));
    }

    [Fact]
    public async Task AuthenticationWorksForAllRolesAndRotatesRefreshTokens()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/patients")).StatusCode);

        var doctor = await Login(client, "+70000000001", "doctor123");
        var nurse = await Login(client, "+70000000002", "nurse123");
        var patient = await Login(client, "+70000000003", "patient123");
        Assert.Equal(UserRole.Doctor, doctor.Role);
        Assert.Equal(UserRole.Nurse, nurse.Role);
        Assert.Equal(UserRole.Patient, patient.Role);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("+70000000003", "wrong"))).StatusCode);

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(nurse.UserId, patient.RefreshToken))).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", CreateToken("3", "Patient", "integration-test-signing-key-at-least-32-bytes", DateTime.UtcNow.AddMinutes(-10)));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/patients")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", CreateToken("3", "Patient",
            "integration-test-signing-key-at-least-32-bytes", issuer: "Untrusted.Issuer"));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/patients")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", CreateToken("3", "Patient",
            "integration-test-signing-key-at-least-32-bytes", audience: "Untrusted.Audience"));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/patients")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;

        var serialized = JsonSerializer.Serialize(patient);
        Assert.DoesNotContain("PasswordHash", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Salt", serialized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("RefreshTokenHash", serialized, StringComparison.OrdinalIgnoreCase);

        var refresh = await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(patient.UserId, patient.RefreshToken));
        Assert.Equal(System.Net.HttpStatusCode.OK, refresh.StatusCode);
        var rotated = (await refresh.Content.ReadFromJsonAsync<Response<AuthData>>())!.Data!;
        Assert.NotEqual(patient.RefreshToken, rotated.RefreshToken);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(patient.UserId, patient.RefreshToken))).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(rotated.UserId, rotated.RefreshToken))).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var user = await db.Users.SingleAsync(x => x.Id == rotated.UserId);
            user.RefreshTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/auth/refresh", new RefreshRequest(rotated.UserId, rotated.RefreshToken))).StatusCode);
    }

    [Fact]
    public async Task AccessIsScopedByPatientAndRoleAndSignedClaimsCannotBeForged()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var otherDoctor = NewUser<Doctor>("+79990000101", "Другой", "Врач");
            var otherPatient = NewUser<Patient>("+79990000102", "Чужой", "Пациент");
            otherPatient.Doctor = otherDoctor;
            db.Users.AddRange(otherDoctor, otherPatient);
            await db.SaveChangesAsync();
        }

        var doctor = await Login(client, "+70000000001", "doctor123");
        var nurse = await Login(client, "+70000000002", "nurse123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/patients/3")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await client.GetAsync("/api/patients/5")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/api/patients/3/statistics")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await client.GetAsync("/api/patients/5")).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await client.GetAsync("/api/patients/3/statistics")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new("Bearer", CreateToken("3", "Doctor", "wrong-signing-key-that-is-long-enough-123456"));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/api/patients")).StatusCode);
    }

    [Fact]
    public async Task RegistrationRejectsDuplicatePhoneAndFullName()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var doctor = await Login(client, "+70000000001", "doctor123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);
        var request = new PatientCreateRequest("+79990000201", "Мария", "Новая", null, "a-strong-demo-password");
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/patients", request)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/patients", request with { Phone = "+79990000202" })).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/patients", request with { Phone = "+79990000203", FirstName = "Мария", LastName = "  Новая " })).StatusCode);

        var nurse = await Login(client, "+70000000002", "nurse123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/patients", request with { Phone = "+79990000204" })).StatusCode);
    }

    [Fact]
    public async Task DeviceReplacementIsAllOrNothingAndScheduleValidatesAndPersistsWholeCollection()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var doctor = await Login(client, "+70000000001", "doctor123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);

        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/patients/3/devices", new[] { 1, 2 })).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Conflict, (await client.PutAsJsonAsync("/api/patients/3/devices", new[] { 1, 999 })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Equal(new int[] { 1, 2 }, await db.Devices.Where(x => x.PatientId == 3).OrderBy(x => x.Id).Select(x => x.Id).ToArrayAsync());
        }

        var invalid = new ScheduleData(new TimeOnly(8, 0),
        [
            new ScheduleUnitData(1, 1m, 1, 1, new TimeOnly(8, 0)),
            new ScheduleUnitData(2, 1m, 2, 5, new TimeOnly(9, 0))
        ]);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/patients/3/schedule", invalid)).StatusCode);
        var valid = invalid with { LoadingTime = new TimeOnly(6, 0) };
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PutAsJsonAsync("/api/patients/3/schedule", valid)).StatusCode);
        var read = await client.GetFromJsonAsync<Response<ScheduleData>>("/api/patients/3/schedule");
        Assert.Equal(2, read!.Data!.Units.Count);
        Assert.Equal(new TimeOnly(6, 0), read.Data.LoadingTime);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.DeleteAsync("/api/patients/3/schedule")).StatusCode);
        Assert.Null((await client.GetFromJsonAsync<Response<ScheduleData>>("/api/patients/3/schedule"))!.Data);
    }

    [Fact]
    public async Task NurseAssignmentIsValidatedAndNurseCanServeMultiplePatients()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var doctor = await Login(client, "+70000000001", "doctor123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);
        var second = await client.PostAsJsonAsync("/api/patients", new PatientCreateRequest("+79990000301", "Второй", "Пациент", null, "strong-test-password"));
        Assert.Equal(System.Net.HttpStatusCode.OK, second.StatusCode);
        var secondPatient = (await second.Content.ReadFromJsonAsync<Response<PatientInfo>>())!.Data!;
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PutAsync("/api/patients/3/nurse?nurseId=2", null)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PutAsync($"/api/patients/{secondPatient.Id}/nurse?nurseId=2", null)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await client.PutAsync("/api/patients/3/nurse?nurseId=999", null)).StatusCode);

        var nurse = await Login(client, "+70000000002", "nurse123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);
        var patients = await client.GetFromJsonAsync<Response<IReadOnlyList<PatientInfo>>>("/api/patients");
        Assert.Contains(patients!.Data!, x => x.Id == 3);
        Assert.Contains(patients.Data!, x => x.Id == secondPatient.Id);
    }

    [Fact]
    public async Task YesterdayReportRequiresCompleteExactSetAndArchivesAtomically()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var doctor = await Login(client, "+70000000001", "doctor123");
        var nurse = await Login(client, "+70000000002", "nurse123");
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();

        DateOnly firstDate;
        int[] taskIds;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            firstDate = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => x.Date).FirstAsync();
            var tasks = await db.ScheduleTasks.Where(x => x.PatientId == 3 && x.Date == firstDate).OrderBy(x => x.Id).ToListAsync();
            taskIds = tasks.Select(x => x.Id).ToArray();
            Assert.Equal(2, taskIds.Length);
            tasks[0].PresumedIntake = false;
            tasks[0].Confirmed = null;
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");
        var advanced = await client.PostAsJsonAsync("/api/dev/time/advance", new DemoClockRequest(24 * 60));
        client.DefaultRequestHeaders.Remove("X-Device-Key");
        Assert.Equal(System.Net.HttpStatusCode.OK, advanced.StatusCode);
        await generator.GenerateForToday();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var today = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => x.Date).FirstAsync();
            Assert.Equal(firstDate.AddDays(1), today);
            var loading = await db.LoadingTasks.SingleAsync(x => x.PatientId == 3 && x.Date == today);
            loading.IsCompleted = true;
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);
        var reportResponse = await client.GetAsync("/api/patients/3/yesterday");
        Assert.Equal(System.Net.HttpStatusCode.OK, reportResponse.StatusCode);
        var report = (await reportResponse.Content.ReadFromJsonAsync<Response<YesterdayIntakes>>())!.Data!;
        Assert.Equal(firstDate, report.Date);
        Assert.Equal(2, report.Tasks.Count);
        Assert.Contains(report.Tasks, x => !x.PresumedIntake && x.Confirmed is null);

        var incomplete = new YesterdayReportRequest(firstDate, [new IntakeConfirmation(taskIds[0], true)]);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/patients/3/yesterday/confirm", incomplete)).StatusCode);
        var foreignId = new YesterdayReportRequest(firstDate, taskIds.Select(x => new IntakeConfirmation(x, true)).Append(new IntakeConfirmation(999_999, false)).ToArray());
        Assert.Equal(System.Net.HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/patients/3/yesterday/confirm", foreignId)).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync("/api/patients/3/yesterday/confirm", new YesterdayReportRequest(firstDate.AddDays(-1), []))).StatusCode);

        var confirmations = new YesterdayReportRequest(firstDate,
        [
            new IntakeConfirmation(taskIds[0], true),
            new IntakeConfirmation(taskIds[1], false)
        ]);
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/patients/3/yesterday/confirm", confirmations)).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Empty(await db.ScheduleTasks.Where(x => x.PatientId == 3 && x.Date == firstDate).ToListAsync());
            var archive = await db.ScheduleArchive.Where(x => x.PatientId == 3 && x.Date == firstDate).OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(2, archive.Count);
            Assert.All(archive, x => Assert.True(x.IsReviewed));
        }
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);
        var statistics = await client.GetFromJsonAsync<Response<IReadOnlyList<ArchiveInfo>>>("/api/patients/3/statistics");
        Assert.Equal(2, statistics!.Data!.Count);
    }

    [Fact]
    public async Task NotificationsArePrivateAndRemainPendingUntilTheirRecipientAcknowledges()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var eventId = Guid.NewGuid();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            db.Notifications.Add(new UserNotification { EventId = eventId, RecipientUserId = 2, Type = "LOADING_REMINDER", Message = "Загрузите устройство", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }

        var patient = await Login(client, "+70000000003", "patient123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", patient.AccessToken);
        var patientAck = await client.PostAsJsonAsync("/api/notifications/ack", new[] { eventId });
        Assert.Equal(0, (await patientAck.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("acknowledged").GetInt32());
        Assert.Empty((await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications"))!.Data!);

        var nurse = await Login(client, "+70000000002", "nurse123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);
        var pending = await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications");
        Assert.Contains(pending!.Data!, x => x.EventId == eventId);
        Assert.Equal(1, (await (await client.PostAsJsonAsync("/api/notifications/ack", new[] { eventId })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("acknowledged").GetInt32());
        Assert.DoesNotContain((await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications"))!.Data!, x => x.EventId == eventId);
    }

    [Fact]
    public async Task RepeatedNotLoadedRequestsCreateOneStableLoadingRequiredNotification()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();
        int taskId; int cellId; int deviceId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var date = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => x.Date).FirstAsync();
            var task = await db.ScheduleTasks.Where(x => x.PatientId == 3 && x.Date == date).OrderBy(x => x.Id).FirstAsync();
            task.PlannedTime = DateTimeOffset.UtcNow.AddMinutes(-5);
            taskId = task.Id; cellId = task.CellId; deviceId = task.DeviceId;
            await db.SaveChangesAsync();
        }

        var patient = await Login(client, "+70000000003", "patient123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", patient.AccessToken);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var response = await client.PostAsJsonAsync($"/api/intakes/{taskId}/unlock", new UnlockRequest(deviceId, cellId));
            Assert.Equal(System.Net.HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("NOT_LOADED", await response.Content.ReadAsStringAsync());
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var events = await db.Notifications.Where(x => x.Type == "LOADING_REQUIRED" && x.RecipientUserId == 2).ToListAsync();
            Assert.Single(events);
            Assert.Null(events[0].AcknowledgedAt);
        }
    }

    [Fact]
    public async Task IntakeCallbackUsesPhysicalTimeShiftsOnceAndNotifiesAllRecipients()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();
        int deviceId; int cellId; int taskId; int laterTaskId;
        DateOnly date;
        var openedAt = DateTimeOffset.UtcNow;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            date = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => x.Date).FirstAsync();
            var tasks = await db.ScheduleTasks.Where(x => x.PatientId == 3 && x.Date == date).OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(2, tasks.Count);
            openedAt = DateTimeOffset.UtcNow;
            tasks[0].PlannedTime = openedAt.AddMinutes(-20);
            tasks[1].PlannedTime = openedAt.AddMinutes(30);
            taskId = tasks[0].Id; laterTaskId = tasks[1].Id;
            deviceId = tasks[0].DeviceId; cellId = tasks[0].CellId;
            var loading = await db.LoadingTasks.SingleAsync(x => x.PatientId == 3 && x.Date == date);
            loading.IsCompleted = true;
            var cell = await db.Cells.SingleAsync(x => x.DeviceId == deviceId && x.Id == cellId);
            cell.State = MedicationSystem.Shared.CellState.Unlocked;
            cell.Mode = MedicationSystem.Shared.AccessMode.Intake;
            await db.SaveChangesAsync();
        }

        var physicalTime = openedAt.AddMinutes(-10);
        var stateEvent = new CellStateChangedEvent(Guid.NewGuid(), deviceId, cellId, CellState.Opened, physicalTime);
        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/api/device/{deviceId}/cells/{cellId}/state", stateEvent)).StatusCode);
        var duplicate = await client.PostAsJsonAsync($"/api/device/{deviceId}/cells/{cellId}/state", stateEvent);
        Assert.Equal(System.Net.HttpStatusCode.OK, duplicate.StatusCode);
        var duplicateBody = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(duplicateBody.GetProperty("duplicate").GetBoolean());
        var repeatedState = stateEvent with { EventId = Guid.NewGuid() };
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync($"/api/device/{deviceId}/cells/{cellId}/state", repeatedState)).StatusCode);
        client.DefaultRequestHeaders.Remove("X-Device-Key");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var first = await db.ScheduleTasks.SingleAsync(x => x.Id == taskId);
            var later = await db.ScheduleTasks.SingleAsync(x => x.Id == laterTaskId);
            Assert.True(first.IsCompleted);
            Assert.True(first.PresumedIntake);
            Assert.Null(first.Confirmed);
            Assert.Equal(physicalTime, first.ActualTime);
            Assert.Equal(openedAt.AddMinutes(40).UtcTicks, later.PlannedTime.UtcTicks);
            Assert.Equal(TimeSpan.FromMinutes(10), await db.Users.OfType<Patient>().Where(x => x.Id == 3).Select(x => x.Offset).SingleAsync());
            Assert.Equal(3, await db.Notifications.CountAsync(x => x.Type == "PRESUMED_INTAKE" && (x.RecipientUserId == 1 || x.RecipientUserId == 2 || x.RecipientUserId == 3)));
        }
    }

    [Fact]
    public async Task DeviceCallbacksRejectImpossibleTransitionsAndEventIdPayloadConflicts()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var cell = await db.Cells.SingleAsync(x => x.DeviceId == 3 && x.Id == 9);
            cell.State = CellState.Unlocked;
            cell.Mode = AccessMode.Loading;
            await db.SaveChangesAsync();
        }

        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");
        var opened = new CellStateChangedEvent(Guid.NewGuid(), 3, 9, CellState.Opened, DateTimeOffset.UtcNow);
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/device/3/cells/9/state", opened)).StatusCode);
        var conflictingReplay = await client.PostAsJsonAsync("/api/device/3/cells/9/state",
            opened with { State = CellState.Unlocked, OccurredAt = opened.OccurredAt.AddSeconds(1) });
        Assert.Equal(System.Net.HttpStatusCode.Conflict, conflictingReplay.StatusCode);

        var impossibleClose = await client.PostAsJsonAsync("/api/device/3/cells/9/state",
            new CellStateChangedEvent(Guid.NewGuid(), 3, 9, CellState.Blocked, DateTimeOffset.UtcNow));
        Assert.Equal(System.Net.HttpStatusCode.Conflict, impossibleClose.StatusCode); // OPENED -> BLOCKED is forbidden
        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
        var persisted = await verifyDb.Cells.SingleAsync(x => x.DeviceId == 3 && x.Id == 9);
        Assert.Equal(CellState.Opened, persisted.State);
    }

    [Fact]
    public async Task AsyncCommandResultUpdatesStateAndIsIdempotentlyAcknowledged()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();

        var commandId = Guid.NewGuid();
        var operationId = Guid.NewGuid();
        var command = new DeviceCommand(commandId, 3, 9, DeviceCommandType.Unlock, true, operationId);
        factory.Services.GetRequiredService<PendingCommandRegistry>().Register(new PendingDeviceCommand(
            command, operationId, DeviceCommandPurpose.LoadingUnlock, 3, 2, DateTimeOffset.UtcNow.AddSeconds(10)));
        var result = new DeviceCommandResult(commandId, 3, 9, true, null,
        [
            new CellInfo(9, CellState.Unlocked, false),
            new CellInfo(10, CellState.Blocked, false),
            new CellInfo(11, CellState.Blocked, false),
            new CellInfo(12, CellState.Blocked, false)
        ], DateTimeOffset.UtcNow);
        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");

        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/device-events/command-result", result)).StatusCode);
        var replay = await client.PostAsJsonAsync("/api/device-events/command-result", result);
        Assert.Equal(System.Net.HttpStatusCode.OK, replay.StatusCode);
        Assert.True((await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("duplicate").GetBoolean());

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
        var cells = await db.Cells.Where(x => x.DeviceId == 3).OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(CellState.Unlocked, cells[0].State);
        Assert.Equal(AccessMode.Loading, cells[0].Mode);
        Assert.All(cells.Skip(1), cell => Assert.Equal(CellState.Blocked, cell.State));
        Assert.Single(await db.Notifications.Where(x => x.Type == "COMMAND_RESULT" && x.RecipientUserId == 2).ToListAsync());
    }

    [Fact]
    public async Task LoadingUnlockReturnsAcceptedAndDoesNotAssumePhysicalSuccess()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();
        var nurse = await Login(client, "+70000000002", "nurse123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);

        var response = await client.PostAsJsonAsync("/api/patients/3/loading/unlock", new UnlockRequest(3, 9));
        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        var accepted = (await response.Content.ReadFromJsonAsync<Response<CommandAccepted>>())!.Data!;
        Assert.Equal("ACCEPTED", accepted.Status);
        Assert.True(factory.Services.GetRequiredService<PendingCommandRegistry>().IsPending(accepted.CommandId));

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
        var cell = await db.Cells.SingleAsync(x => x.DeviceId == 3 && x.Id == 9);
        Assert.Equal(CellState.Blocked, cell.State);
        Assert.Equal(AccessMode.Loading, cell.Mode);
        Assert.False(cell.IsStateUnconfirmed);
    }

    [Fact]
    public async Task DirectUnlockLogsOnlyConfirmedSuccessAndQueuesAutomaticLockAfterClose()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var doctor = await Login(client, "+70000000001", "doctor123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);

        var response = await client.PostAsJsonAsync("/api/patients/3/direct-unlock", new UnlockRequest(3, 9));
        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        var acceptedEnvelope = await response.Content.ReadFromJsonAsync<Response<CommandAccepted>>();
        var accepted = acceptedEnvelope?.Data;
        Assert.NotNull(accepted);
        await using (var preResultScope = factory.Services.CreateAsyncScope())
        {
            var db = preResultScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Empty(await db.DirectAccessLogs.ToListAsync());
            Assert.Equal(CellState.Blocked, await db.Cells.Where(x => x.DeviceId == 3 && x.Id == 9).Select(x => x.State).SingleAsync());
        }

        var openedResultAt = DateTimeOffset.UtcNow;
        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");
        var unlockResult = new DeviceCommandResult(accepted!.CommandId, 3, 9, true, null,
        [
            new CellInfo(9, CellState.Unlocked, false),
            new CellInfo(10, CellState.Blocked, false),
            new CellInfo(11, CellState.Blocked, false),
            new CellInfo(12, CellState.Blocked, false)
        ], openedResultAt);
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/device-events/command-result", unlockResult)).StatusCode);
        await using (var afterResultScope = factory.Services.CreateAsyncScope())
        {
            var db = afterResultScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var log = await db.DirectAccessLogs.SingleAsync();
            Assert.Equal(accepted!.OperationId, log.OperationId);
            Assert.Equal(openedResultAt, log.UnlockedAt);
            Assert.Null(log.OpenedAt);
        }

        var openedAt = openedResultAt.AddSeconds(1);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/device/3/cells/9/state",
            new CellStateChangedEvent(Guid.NewGuid(), 3, 9, CellState.Opened, openedAt))).StatusCode);
        var closedAt = openedAt.AddSeconds(5);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/device/3/cells/9/state",
            new CellStateChangedEvent(Guid.NewGuid(), 3, 9, CellState.Unlocked, closedAt))).StatusCode);

        await using var verifyScope = factory.Services.CreateAsyncScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
        var savedLog = await verifyDb.DirectAccessLogs.SingleAsync();
        Assert.Equal(openedAt, savedLog.OpenedAt);
        Assert.Equal(closedAt, savedLog.ClosedAt);
        var cell = await verifyDb.Cells.SingleAsync(x => x.DeviceId == 3 && x.Id == 9);
        Assert.Equal(CellState.Unlocked, cell.State); // LockAll is pending; no physical success is assumed.
        Assert.True(factory.Services.GetRequiredService<PendingCommandRegistry>().HasPending);
    }

    [Fact]
    public async Task UnconfirmedDirectUnlockIsReportedAndBlocksRetry()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var doctor = await Login(client, "+70000000001", "doctor123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);

        var response = await client.PostAsJsonAsync("/api/patients/3/direct-unlock", new UnlockRequest(3, 9));
        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        var accepted = (await response.Content.ReadFromJsonAsync<Response<CommandAccepted>>())!.Data!;
        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");
        var timeout = new DeviceCommandResult(accepted.CommandId, 3, 9, false, "TIMEOUT", [], DateTimeOffset.UtcNow);
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/device-events/command-result", timeout)).StatusCode);

        var states = await client.GetFromJsonAsync<Response<IReadOnlyList<DeviceInfo>>>("/api/patients/3/device-states");
        var device = Assert.Single(states!.Data!, x => x.Id == 3);
        Assert.All(device.Cells, cell => Assert.True(cell.IsStateUnconfirmed));

        var retry = await client.PostAsJsonAsync("/api/patients/3/direct-unlock", new UnlockRequest(3, 9));
        Assert.Equal(System.Net.HttpStatusCode.Conflict, retry.StatusCode);
        var notifications = await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications");
        Assert.Contains(notifications!.Data!, x => x.Type == "COMMAND_RESULT" && x.Message.Contains("состояние ячеек неизвестно", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task DirectAccessLogFailureDoesNotPreventDoorCloseAutoLock()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var doctor = await Login(client, "+70000000001", "doctor123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", doctor.AccessToken);
        await using (var setupScope = factory.Services.CreateAsyncScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER FailDirectLogInsert BEFORE INSERT ON DirectAccessLogs BEGIN SELECT RAISE(FAIL, 'test audit failure'); END;");
        }

        var response = await client.PostAsJsonAsync("/api/patients/3/direct-unlock", new UnlockRequest(3, 9));
        Assert.Equal(System.Net.HttpStatusCode.Accepted, response.StatusCode);
        var accepted = (await response.Content.ReadFromJsonAsync<Response<CommandAccepted>>())!.Data!;
        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");
        var callback = new DeviceCommandResult(accepted.CommandId, 3, 9, true, null,
        [
            new CellInfo(9, CellState.Unlocked, false),
            new CellInfo(10, CellState.Blocked, false),
            new CellInfo(11, CellState.Blocked, false),
            new CellInfo(12, CellState.Blocked, false)
        ], DateTimeOffset.UtcNow);
        Assert.Equal(System.Net.HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/device-events/command-result", callback)).StatusCode);

        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Empty(await db.DirectAccessLogs.ToListAsync());
            Assert.Equal(AccessMode.Direct, await db.Cells.Where(x => x.DeviceId == 3 && x.Id == 9).Select(x => x.Mode).SingleAsync());
        }
        var notifications = await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications");
        Assert.Contains(notifications!.Data!, x => x.Type == "SAVE_ERROR");

        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/device/3/cells/9/state",
            new CellStateChangedEvent(Guid.NewGuid(), 3, 9, CellState.Opened, DateTimeOffset.UtcNow))).StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/device/3/cells/9/state",
            new CellStateChangedEvent(Guid.NewGuid(), 3, 9, CellState.Unlocked, DateTimeOffset.UtcNow.AddSeconds(5)))).StatusCode);
        Assert.True(factory.Services.GetRequiredService<PendingCommandRegistry>().HasPending);
    }

    [Fact]
    public async Task LoadingCompleteBatchWaitsForEveryLockAllResultThenAppliesDelayOnce()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();
        var now = factory.Services.GetRequiredService<TimeProvider>().GetLocalNow();
        var firstPlannedAt = now.AddMinutes(-5);
        int loadingId;
        DateOnly date;
        int[] devices;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var loading = await db.LoadingTasks.Include(x => x.RequiredCells).SingleAsync(x => x.PatientId == 3);
            loadingId = loading.Id;
            date = loading.Date;
            foreach (var required in loading.RequiredCells) required.IsLoaded = true;
            var tasks = await db.ScheduleTasks.Where(x => x.PatientId == 3 && x.Date == date).OrderBy(x => x.Id).ToListAsync();
            tasks[0].PlannedTime = firstPlannedAt;
            tasks[1].PlannedTime = now.AddMinutes(25);
            devices = await db.Devices.Where(x => x.PatientId == 3).Select(x => x.Id).Order().ToArrayAsync();
            await db.SaveChangesAsync();
        }

        var registry = factory.Services.GetRequiredService<PendingCommandRegistry>();
        var batchId = Guid.NewGuid();
        registry.RegisterBatch(batchId, devices.Length);
        var batchResults = new List<DeviceCommandResult>();
        foreach (var deviceId in devices)
        {
            var command = new DeviceCommand(Guid.NewGuid(), deviceId, 0, DeviceCommandType.LockAll, OperationId: batchId);
            registry.Register(new PendingDeviceCommand(command, batchId, DeviceCommandPurpose.LoadingComplete,
                3, 2, DateTimeOffset.UtcNow.AddSeconds(10), TaskId: loadingId, BatchId: batchId));
            int[] cellIds;
            await using (var cellScope = factory.Services.CreateAsyncScope())
            {
                cellIds = await cellScope.ServiceProvider.GetRequiredService<MedicalDbContext>()
                    .Cells.Where(x => x.DeviceId == deviceId).Select(x => x.Id).ToArrayAsync();
            }
            batchResults.Add(new DeviceCommandResult(command.CommandId, deviceId, 0, true, null,
                cellIds.Select(cellId => new CellInfo(cellId, CellState.Blocked, false)).ToArray(), DateTimeOffset.UtcNow));
        }

        client.DefaultRequestHeaders.Add("X-Device-Key", "test-device-key");
        for (var index = 0; index < batchResults.Count; index++)
        {
            var response = await client.PostAsJsonAsync("/api/device-events/command-result", batchResults[index]);
            Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
            if (index < batchResults.Count - 1)
            {
                await using var midScope = factory.Services.CreateAsyncScope();
                var midDb = midScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
                Assert.False(await midDb.LoadingTasks.Where(x => x.Id == loadingId).Select(x => x.IsCompleted).SingleAsync());
            }
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var loading = await db.LoadingTasks.SingleAsync(x => x.Id == loadingId);
            Assert.True(loading.IsCompleted);
            var completedAt = loading.CompletedAt!.Value;
            var expectedDelay = completedAt - firstPlannedAt;
            Assert.True(expectedDelay > TimeSpan.FromMinutes(5));
            Assert.Equal(expectedDelay, await db.Users.OfType<Patient>().Where(x => x.Id == 3).Select(x => x.Offset).SingleAsync());
            var tasks = await db.ScheduleTasks.Where(x => x.PatientId == 3 && x.Date == date).OrderBy(x => x.Id).ToListAsync();
            Assert.Equal(completedAt.UtcTicks, tasks[0].PlannedTime.UtcTicks);
            Assert.Equal(completedAt.AddMinutes(30).UtcTicks, tasks[1].PlannedTime.UtcTicks);
        }

        var replay = await client.PostAsJsonAsync("/api/device-events/command-result", batchResults[^1]);
        Assert.True((await replay.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("duplicate").GetBoolean());
        await using var finalScope = factory.Services.CreateAsyncScope();
        var finalDb = finalScope.ServiceProvider.GetRequiredService<MedicalDbContext>();
        Assert.True(await finalDb.Users.OfType<Patient>().Where(x => x.Id == 3).Select(x => x.Offset).SingleAsync() > TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task ReminderFlagsFollowRecipientAcksAndPollingKeepsStableEventIds()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var generator = factory.Services.GetServices<IHostedService>().OfType<DailyTaskGenerator>().Single();
        await generator.GenerateForToday();
        var now = factory.Services.GetRequiredService<TimeProvider>().GetLocalNow();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var date = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => x.Date).FirstAsync();
            var loading = await db.LoadingTasks.SingleAsync(x => x.PatientId == 3 && x.Date == date);
            loading.PlannedTime = now.AddMinutes(-30);
            loading.ReminderSent = false;
            loading.OverdueNotified = false;
            var tasks = await db.ScheduleTasks.Where(x => x.PatientId == 3 && x.Date == date).ToListAsync();
            foreach (var task in tasks) task.PlannedTime = now.AddMinutes(-10);
            await db.SaveChangesAsync();
        }

        await generator.CheckRemindersForToday();
        var nurse = await Login(client, "+70000000002", "nurse123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);
        var firstPoll = (await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications"))!.Data!;
        var loadingReminder = Assert.Single(firstPoll, x => x.Type == "LOADING_REMINDER");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var patientName = await db.Patients.Where(x => x.Id == 3)
                .Select(x => x.FirstName + " " + x.LastName).SingleAsync();
            Assert.Contains(patientName, loadingReminder.Message);
            var overdue = await db.Notifications.SingleAsync(x => x.Type == "LOADING_OVERDUE");
            Assert.Contains(patientName, overdue.Message);
        }
        Assert.DoesNotContain(firstPoll, x => x.Type == "INTAKE_REMINDER");
        Assert.Equal(loadingReminder.EventId,
            Assert.Single((await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications"))!.Data!, x => x.Type == "LOADING_REMINDER").EventId);
        await client.PostAsJsonAsync("/api/notifications/ack", new[] { loadingReminder.EventId });
        await generator.CheckRemindersForToday();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.True(await db.LoadingTasks.Select(x => x.ReminderSent).SingleAsync());
            Assert.False(await db.LoadingTasks.Select(x => x.OverdueNotified).SingleAsync());
        }
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var date = await db.DailyRuns.OrderByDescending(x => x.Date).Select(x => x.Date).FirstAsync();
            (await db.LoadingTasks.SingleAsync(x => x.PatientId == 3 && x.Date == date)).IsCompleted = true;
            await db.SaveChangesAsync();
        }
        await generator.CheckRemindersForToday();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.True(await db.LoadingTasks.Select(x => x.ReminderSent).SingleAsync());
            Assert.False(await db.LoadingTasks.Select(x => x.OverdueNotified).SingleAsync()); // doctor has not acknowledged overdue alert
            var intakeEvents = await db.Notifications.Where(x => x.Type == "INTAKE_REMINDER").ToListAsync();
            Assert.Equal(4, intakeEvents.Count); // two tasks to patient and nurse, deduplicated across timer ticks
            Assert.All(intakeEvents.Where(x => x.RecipientUserId == 2), x => Assert.Contains("Пётр Пациент", x.Message));
        }

        var patient = await Login(client, "+70000000003", "patient123");
        client.DefaultRequestHeaders.Authorization = new("Bearer", patient.AccessToken);
        var patientIntakeIds = (await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications"))!.Data!.Where(x => x.Type == "INTAKE_REMINDER").Select(x => x.EventId).ToArray();
        Assert.Equal(2, patientIntakeIds.Length);
        await client.PostAsJsonAsync("/api/notifications/ack", patientIntakeIds);
        await generator.CheckRemindersForToday();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.All(await db.ScheduleTasks.ToListAsync(), x => Assert.False(x.ReminderSent));
        }

        client.DefaultRequestHeaders.Authorization = new("Bearer", nurse.AccessToken);
        var nurseIntakeIds = (await client.GetFromJsonAsync<Response<IReadOnlyList<NotificationData>>>("/api/notifications"))!.Data!.Where(x => x.Type == "INTAKE_REMINDER").Select(x => x.EventId).ToArray();
        Assert.Equal(2, nurseIntakeIds.Length);
        await client.PostAsJsonAsync("/api/notifications/ack", nurseIntakeIds);
        await generator.CheckRemindersForToday();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.All(await db.ScheduleTasks.ToListAsync(), x => Assert.True(x.ReminderSent));
        }
    }

    private static async Task<AuthData> Login(HttpClient client, string phone, string password)
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(phone, password));
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Response<AuthData>>())!.Data!;
    }

    private static T NewUser<T>(string phone, string firstName, string lastName) where T : User, new()
    {
        return new T
        {
            Phone = phone,
            FirstName = firstName,
            LastName = lastName,
            FullNameNormalized = $"{lastName.ToUpperInvariant()} {firstName.ToUpperInvariant()}",
            PasswordHash = "test-only",
            Salt = "test-only"
        };
    }

    private static string CreateToken(string userId, string role, string key, DateTime? expiresAt = null,
        string issuer = "MedicationSystem", string audience = "MedicationSystem.Client")
    {
        var signing = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(issuer, audience,
            [new Claim(ClaimTypes.NameIdentifier, userId), new Claim(ClaimTypes.Role, role)],
            expires: expiresAt ?? DateTime.UtcNow.AddMinutes(5), signingCredentials: signing);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private sealed class ServerFactory : WebApplicationFactory<Program>
    {
        private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"medication-system-{Guid.NewGuid():N}.db");
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:MedicationSystem"] = $"Data Source={_databasePath}",
                ["Seed:Enabled"] = "true",
                ["Device:MachineKey"] = "test-device-key",
                ["Jwt:SigningKey"] = "integration-test-signing-key-at-least-32-bytes"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<MedicalDbContext>();
                services.RemoveAll<DbContextOptions<MedicalDbContext>>();
                services.AddDbContext<MedicalDbContext>(options => options.UseSqlite($"Data Source={_databasePath}"));
                services.RemoveAll<IRealDeviceConnector>();
                services.AddSingleton<IRealDeviceConnector, AcceptedCommandConnector>();
            });
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            foreach (var suffix in new[] { "", "-shm", "-wal" })
                try { File.Delete(_databasePath + suffix); } catch (IOException) { }
        }
    }

    private sealed class AcceptedCommandConnector : IRealDeviceConnector
    {
        public Task<bool?> SubmitAsync(DeviceCommand command, CancellationToken ct = default) => Task.FromResult<bool?>(true);
    }
}
