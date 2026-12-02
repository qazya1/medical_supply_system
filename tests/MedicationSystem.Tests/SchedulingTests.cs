using MedicationSystem.Server.Data;
using MedicationSystem.Server.Devices;
using MedicationSystem.Server.Domain;
using MedicationSystem.Server.Scheduling;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedicationSystem.Tests;

public sealed class SchedulingTests
{
    [Fact]
    public void ConfiguredClockUsesRequestedTimezoneWhileKeepingSystemTime()
    {
        var local = new ConfiguredTimeProvider(TimeZoneInfo.FindSystemTimeZoneById("UTC"));
        Assert.Equal(TimeSpan.Zero, local.GetLocalNow().Offset);

        var demo = new DemoTimeProvider(TimeZoneInfo.FindSystemTimeZoneById("UTC"));
        var start = demo.GetUtcNow();
        demo.Advance(TimeSpan.FromMinutes(15));
        Assert.InRange((demo.GetUtcNow() - start).TotalSeconds, 899, 901);
        Assert.Equal(TimeSpan.Zero, demo.GetLocalNow().Offset);
    }

    [Fact]
    public void LoadingDelayUsesEarliestIncompleteIntakeAndShiftsOnlyIncompleteTasks()
    {
        var patient = new Patient { Offset = TimeSpan.FromMinutes(5) };
        var day = new DateOnly(2026, 11, 30);
        var completed = new ScheduleTask { Id = 1, PatientId = 1, Date = day, PlannedTime = At(8, 0), IsCompleted = true };
        var firstPending = new ScheduleTask { Id = 2, PatientId = 1, Date = day, PlannedTime = At(9, 0) };
        var secondPending = new ScheduleTask { Id = 3, PatientId = 1, Date = day, PlannedTime = At(10, 0) };

        var delay = ScheduleTimeAdjuster.ApplyLoadingCompletion(patient, [completed, firstPending, secondPending], At(9, 30));

        Assert.Equal(TimeSpan.FromMinutes(30), delay);
        Assert.Equal(At(8, 0), completed.PlannedTime);
        Assert.Equal(At(9, 30), firstPending.PlannedTime);
        Assert.Equal(At(10, 30), secondPending.PlannedTime);
        Assert.Equal(TimeSpan.FromMinutes(35), patient.Offset);
    }

    [Fact]
    public void PresumedIntakeShiftsLaterTasksByStableTimeAndIdOrderOnlyOnce()
    {
        var patient = new Patient();
        var day = new DateOnly(2026, 11, 30);
        var first = new ScheduleTask { Id = 10, PatientId = 1, Date = day, PlannedTime = At(9, 0) };
        var tiedLater = new ScheduleTask { Id = 11, PatientId = 1, Date = day, PlannedTime = At(9, 0) };
        var alreadyCompleted = new ScheduleTask { Id = 12, PatientId = 1, Date = day, PlannedTime = At(9, 0), IsCompleted = true };
        var next = new ScheduleTask { Id = 13, PatientId = 1, Date = day, PlannedTime = At(13, 0) };
        var afterNext = new ScheduleTask { Id = 14, PatientId = 1, Date = day, PlannedTime = At(15, 0) };
        var tasks = new[] { first, tiedLater, alreadyCompleted, next, afterNext };

        var firstDelay = ScheduleTimeAdjuster.ApplyPresumedIntake(patient, first, tasks, At(9, 20));
        var secondDelay = ScheduleTimeAdjuster.ApplyPresumedIntake(patient, next, tasks, At(13, 35));

        Assert.Equal(TimeSpan.FromMinutes(20), firstDelay);
        Assert.Equal(TimeSpan.FromMinutes(15), secondDelay);
        Assert.Equal(TimeSpan.FromMinutes(35), patient.Offset);
        Assert.True(first.IsCompleted);
        Assert.True(first.PresumedIntake);
        Assert.Equal(At(9, 20), first.ActualTime);
        Assert.Equal(At(9, 20), tiedLater.PlannedTime);
        Assert.Equal(At(9, 0), alreadyCompleted.PlannedTime);
        Assert.Equal(At(13, 20), next.PlannedTime); // its actual plan includes the first delay
        Assert.Equal(At(15, 35), afterNext.PlannedTime); // the second late opening shifts following tasks only
    }

    [Fact]
    public async Task DailyTasksAreIdempotentAndDayTransitionWaitsForBlockedCells()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var clock = new TestClock(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
        var operations = new OperationCoordinator();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<MedicalDbContext>(o => o.UseSqlite(connection));
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton(operations);
        await using var provider = services.BuildServiceProvider();
        var scopes = provider.GetRequiredService<IServiceScopeFactory>();
        var generator = new DailyTaskGenerator(scopes, clock, operations, NullLogger<DailyTaskGenerator>.Instance);

        int patientId; int cellId;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            await db.Database.MigrateAsync();
            var doctor = new Doctor { Phone = "d1", FirstName = "Врач", LastName = "Тест", FullNameNormalized = "ТЕСТ ВРАЧ", PasswordHash = "x", Salt = "x" };
            var patient = new Patient { Phone = "p1", FirstName = "Пациент", LastName = "Тест", FullNameNormalized = "ТЕСТ ПАЦИЕНТ", PasswordHash = "x", Salt = "x", Doctor = doctor, Offset = TimeSpan.FromHours(2) };
            var device = new Device(); var cell = new Cell(); device.Cells.Add(cell); patient.Devices.Add(device);
            var drug = new Drug { Name = "Препарат" };
            db.Users.AddRange(doctor, patient); db.Drugs.Add(drug); await db.SaveChangesAsync();
            db.Schedules.Add(new Schedule { PatientId = patient.Id, LoadingTime = new TimeOnly(6, 0), Units = [new ScheduleUnit { DrugId = drug.Id, Dose = 1, DeviceId = device.Id, CellId = cell.Id, PlannedTime = new TimeOnly(8, 0) }] });
            await db.SaveChangesAsync(); patientId = patient.Id; cellId = cell.Id;
        }

        await generator.GenerateForToday();
        await generator.GenerateForToday();
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Equal(1, await db.LoadingTasks.CountAsync());
            Assert.Equal(1, await db.ScheduleTasks.CountAsync());
            Assert.Equal(TimeSpan.Zero, await db.Users.OfType<Patient>().Where(x => x.Id == patientId).Select(x => x.Offset).SingleAsync());
            var originalTask = await db.ScheduleTasks.SingleAsync();
            originalTask.PresumedIntake = false;
            originalTask.Confirmed = null;
            var schedule = await db.Schedules.Include(x => x.Units).SingleAsync();
            schedule.Units[0].PlannedTime = new TimeOnly(10, 0);
            await db.SaveChangesAsync();
            var cell = await db.Cells.SingleAsync(x => x.Id == cellId); cell.State = MedicationSystem.Shared.CellState.Unlocked; cell.Mode = MedicationSystem.Shared.AccessMode.Loading; await db.SaveChangesAsync();
        }

        clock.Advance(TimeSpan.FromDays(1));
        await generator.GenerateForToday();
        Assert.True(operations.IsTransitioning);
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Equal(1, await db.DailyRuns.CountAsync());
            var cell = await db.Cells.SingleAsync(x => x.Id == cellId); cell.State = MedicationSystem.Shared.CellState.Blocked; cell.Mode = MedicationSystem.Shared.AccessMode.None; cell.IsStateUnconfirmed = true; await db.SaveChangesAsync();
        }
        await generator.GenerateForToday();
        Assert.True(operations.IsTransitioning);
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Equal(1, await db.DailyRuns.CountAsync());
            var cell = await db.Cells.SingleAsync(x => x.Id == cellId); cell.IsStateUnconfirmed = false; await db.SaveChangesAsync();
        }
        await generator.GenerateForToday();
        Assert.False(operations.IsTransitioning);
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            Assert.Equal(2, await db.DailyRuns.CountAsync());
            Assert.Equal(2, await db.ScheduleTasks.CountAsync()); // yesterday remains available for review
            Assert.Equal(2, await db.LoadingTasks.CountAsync());
            Assert.Contains(await db.ScheduleTasks.Where(x => x.Date == new DateOnly(2026, 12, 1)).ToListAsync(), x => TimeZoneInfo.ConvertTime(x.PlannedTime, TimeZoneInfo.Local).Hour == 10);
            Assert.Contains(await db.ScheduleTasks.Where(x => x.Date == new DateOnly(2026, 11, 30)).ToListAsync(), x => TimeZoneInfo.ConvertTime(x.PlannedTime, TimeZoneInfo.Local).Hour == 8);
            var patient = await db.Users.OfType<Patient>().SingleAsync(x => x.Id == patientId);
            patient.Offset = TimeSpan.FromMinutes(45);
            await db.SaveChangesAsync();
        }

        clock.Advance(TimeSpan.FromDays(1));
        await generator.GenerateForToday();
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MedicalDbContext>();
            var archived = await db.ScheduleArchive.SingleAsync();
            Assert.Equal(new DateOnly(2026, 11, 30), archived.Date);
            Assert.False(archived.PresumedIntake);
            Assert.Null(archived.Confirmed);
            Assert.False(archived.IsReviewed);
            Assert.DoesNotContain(await db.ScheduleTasks.ToListAsync(), x => x.Date == new DateOnly(2026, 11, 30));
            Assert.Equal(TimeSpan.Zero, await db.Users.OfType<Patient>().Where(x => x.Id == patientId).Select(x => x.Offset).SingleAsync());
        }
    }

    [Fact]
    public void OperationCoordinatorBlocksNewOperationsDuringTransitionButKeepsContinuationsOpen()
    {
        var gate = new OperationCoordinator();
        Assert.True(gate.TryEnter());
        gate.BeginDayTransition();
        Assert.True(gate.HasActiveRequests);
        Assert.False(gate.TryEnter());
        Assert.True(gate.TryEnter(continuation: true));
        gate.Exit(); gate.Exit();
        Assert.False(gate.HasActiveRequests);
        gate.FinishDayTransition();
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public void OperationCoordinatorSerializesActionsForOnePatient()
    {
        var gate = new OperationCoordinator();
        Assert.True(gate.TryEnterPatient(10));
        Assert.False(gate.TryEnterPatient(10));
        Assert.True(gate.TryEnterPatient(11));
        gate.ExitPatient(10);
        Assert.True(gate.TryEnterPatient(10));
        gate.ExitPatient(10);
        gate.ExitPatient(11);
        Assert.False(gate.HasActiveRequests);
    }

    private sealed class TestClock(DateTimeOffset current) : TimeProvider
    {
        public DateTimeOffset Current { get; private set; } = current;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
        public override DateTimeOffset GetUtcNow() => Current;
        public void Advance(TimeSpan amount) => Current = Current.Add(amount);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 11, 30, hour, minute, 0, TimeSpan.Zero);
}
