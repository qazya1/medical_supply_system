using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MedicationSystem.Tests;

public sealed class DatabaseTests
{
    [Fact]
    public async Task InitialMigrationCreatesCoreTables()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MedicalDbContext>().UseSqlite(connection).Options;
        await using var db = new MedicalDbContext(options);

        await db.Database.MigrateAsync();

        var tables = await db.Database.SqlQueryRaw<string>("SELECT name AS Value FROM sqlite_master WHERE type='table'").ToListAsync();
        Assert.Contains("Users", tables);
        Assert.Contains("DailyTasks", tables);
        Assert.Contains("DailyRuns", tables);
        Assert.Contains("ScheduleArchiveUnits", tables);
    }

    [Fact]
    public async Task PhoneUniquenessIsEnforcedBySqliteAcrossUserRoles()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MedicalDbContext>().UseSqlite(connection).Options;
        await using var db = new MedicalDbContext(options);
        await db.Database.MigrateAsync();
        db.Users.AddRange(
            new Doctor { Phone = "70000000000", FirstName = "А", LastName = "Б", FullNameNormalized = "Б А", PasswordHash = "x", Salt = "x" },
            new Nurse { Phone = "70000000000", FirstName = "В", LastName = "Г", FullNameNormalized = "Г В", PasswordHash = "x", Salt = "x" });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task DailyTaskTimeCanBeComparedInSqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MedicalDbContext>().UseSqlite(connection).Options;
        await using var db = new MedicalDbContext(options);
        await db.Database.MigrateAsync();
        var doctor = new Doctor { Phone = "700", FirstName = "Врач", LastName = "Тест", FullNameNormalized = "ТЕСТ ВРАЧ", PasswordHash = "x", Salt = "x" };
        var patient = new Patient { Phone = "701", FirstName = "Пациент", LastName = "Тест", FullNameNormalized = "ТЕСТ ПАЦИЕНТ", PasswordHash = "x", Salt = "x", Doctor = doctor };
        db.Users.AddRange(doctor, patient);
        await db.SaveChangesAsync();
        var dueAt = new DateTimeOffset(2026, 11, 30, 8, 0, 0, TimeSpan.FromHours(3));
        db.LoadingTasks.Add(new ScheduleLoadingTask { PatientId = patient.Id, Date = new DateOnly(2026, 11, 30), PlannedTime = dueAt });
        db.ScheduleTasks.AddRange(
            new ScheduleTask { PatientId = patient.Id, Date = new DateOnly(2026, 11, 30), PlannedTime = dueAt, DrugId = 1, DrugName = "A" },
            new ScheduleTask { PatientId = patient.Id, Date = new DateOnly(2026, 11, 30), PlannedTime = dueAt.AddHours(1), DrugId = 2, DrugName = "B" });
        await db.SaveChangesAsync();

        var due = await db.LoadingTasks.CountAsync(x => x.PlannedTime <= dueAt.AddMinutes(1));

        Assert.Equal(1, due);
        Assert.Equal(2, await db.ScheduleTasks.CountAsync());
        Assert.Equal(dueAt.UtcTicks, (await db.LoadingTasks.SingleAsync()).PlannedTime.UtcTicks);
    }

    [Fact]
    public async Task ScheduleUnitCannotPointAtCellOnAnotherDevice()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MedicalDbContext>().UseSqlite(connection).Options;
        await using var db = new MedicalDbContext(options);
        await db.Database.MigrateAsync();
        var doctor = new Doctor { Phone = "1", FirstName = "Врач", LastName = "Один", FullNameNormalized = "ОДИН ВРАЧ", PasswordHash = "x", Salt = "x" };
        var patient = new Patient { Phone = "2", FirstName = "Пациент", LastName = "Один", FullNameNormalized = "ОДИН ПАЦИЕНТ", PasswordHash = "x", Salt = "x", Doctor = doctor };
        var ownedDevice = new Device(); ownedDevice.Cells.Add(new Cell()); patient.Devices.Add(ownedDevice);
        var otherDevice = new Device();
        db.Users.AddRange(doctor, patient); db.Devices.Add(otherDevice);
        var drug = new Drug { Name = "Лекарство" }; db.Drugs.Add(drug);
        await db.SaveChangesAsync();
        db.Schedules.Add(new Schedule { PatientId = patient.Id, LoadingTime = new TimeOnly(6, 0), Units = [new ScheduleUnit { DrugId = drug.Id, Dose = 1, DeviceId = otherDevice.Id, CellId = ownedDevice.Cells[0].Id, PlannedTime = new TimeOnly(8, 0) }] });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task ScheduleDoseKeepsDecimalPrecision()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MedicalDbContext>().UseSqlite(connection).Options;
        await using var db = new MedicalDbContext(options);
        await db.Database.MigrateAsync();
        const decimal expected = 0.1234567890123456789m;
        var doctor = new Doctor { Phone = "21", FirstName = "Врач", LastName = "Доза", FullNameNormalized = "ДОЗА ВРАЧ", PasswordHash = "x", Salt = "x" };
        var patient = new Patient { Phone = "22", FirstName = "Пациент", LastName = "Доза", FullNameNormalized = "ДОЗА ПАЦИЕНТ", PasswordHash = "x", Salt = "x", Doctor = doctor };
        var device = new Device(); var cell = new Cell(); device.Cells.Add(cell); patient.Devices.Add(device);
        var drug = new Drug { Name = "Тест" }; db.Users.AddRange(doctor, patient); db.Drugs.Add(drug); await db.SaveChangesAsync();
        var schedule = new Schedule { PatientId = patient.Id, LoadingTime = new TimeOnly(6, 0), Units = [new ScheduleUnit { DrugId = drug.Id, Dose = expected, DeviceId = device.Id, CellId = cell.Id, PlannedTime = new TimeOnly(8, 0) }] };
        db.Schedules.Add(schedule); await db.SaveChangesAsync(); db.ChangeTracker.Clear();

        Assert.Equal(expected, await db.ScheduleUnits.Select(x => x.Dose).SingleAsync());
    }
}
