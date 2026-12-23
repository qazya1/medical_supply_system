using Client.Core;
using Client.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Client.Tests;

public sealed class StatisticsTests : IDisposable
{
    private static readonly DateTime Day = new(2020, 12, 3);
    private static readonly StatisticsFilter All = new(null, null, null, null);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("medsys-statistics-");

    [Fact]
    public async Task HistoryUsesExecutionOpeningsOfTheSameScheduleAndKeepsOperatorStatuses()
    {
        var (schedules, events, statistics) = await InitializeAsync();
        var old = await InstallAsync(schedules, Entry(1, Day, new("Example A", 1)));
        var current = await InstallAsync(schedules,
            Entry(1, Day.AddHours(8), new("Example A", 2)),
            Entry(2, Day.AddHours(9), new("Example A", 3)),
            Entry(3, Day.AddHours(10), new("Example A", 4)));
        await schedules.UpdateActualStatusAsync(current.Entries[1].Id, ActualIntakeStatus.Taken);
        await schedules.UpdateActualStatusAsync(current.Entries[2].Id, ActualIntakeStatus.NotTaken);

        var appointment = current.Entries[0].AppointmentTime;
        var opening = appointment.AddMinutes(6);
        await events.SaveEventsAsync([
            new(1, DeviceEventType.CellOpened, appointment.AddHours(-2), current.Id, DeviceState.Loading, 1, null),
            new(2, DeviceEventType.CellUnlocked, appointment, current.Id, DeviceState.Execution, 1, null),
            new(3, DeviceEventType.IntakeDue, appointment, current.Id, DeviceState.Execution, 1, null),
            new(4, DeviceEventType.CellOpened, appointment.AddMinutes(10), current.Id, DeviceState.Execution, 1, null),
            new(5, DeviceEventType.CellOpened, opening, current.Id, DeviceState.Execution, 1, null),
            new(6, DeviceEventType.CellOpened, opening, current.Id, DeviceState.Execution, 1, null),
            new(7, DeviceEventType.CellOpened, opening, current.Id, DeviceState.Execution, 3, null),
            new(8, DeviceEventType.CellOpened, opening, 999, DeviceState.Execution, 1, null)
        ]);

        var result = await statistics.GetStatisticsAsync(All);
        Assert.Equal(new IntakeTotals(4, 1, 1, 1, 1), result.Summary);
        Assert.Equal(new DailyStats(DateOnly.FromDateTime(Day), 4, 1, 1), Assert.Single(result.Daily));
        Assert.Equal(AccessEvidence.NoOpeningRegistered, result.History[0].AccessEvidence);
        Assert.Null(result.History[0].FirstOpenedAt);
        Assert.Null(result.History[0].Deviation);
        Assert.Equal(old.Id, result.History[0].ScheduleId);
        Assert.Equal(ActualIntakeStatus.Taken, result.History[2].Entry.ActualStatus);
        Assert.Equal(ActualIntakeStatus.NotTaken, result.History[3].Entry.ActualStatus);
        Assert.Equal(AccessEvidence.AccessRegistered, result.History[3].AccessEvidence);

        var details = await statistics.GetIntakeDetailsAsync(current.Entries[0].Id);
        Assert.Equal(ActualIntakeStatus.Unknown, details.Entry.ActualStatus);
        Assert.Equal(AccessEvidence.AccessRegistered, details.AccessEvidence);
        Assert.Equal(opening, details.FirstOpenedAt);
        Assert.Equal(TimeSpan.FromMinutes(6), details.Deviation);
        Assert.Equal(3, details.OpeningCount);
        Assert.Equal(2, details.RepeatedOpeningCount);
        Assert.Equal(new long[] { 1, 2, 3, 5, 6, 4 }, details.Events.Select(item => item.EventId));

        await events.SaveEventsAsync([
            new(9, DeviceEventType.CellOpened, appointment.AddMinutes(-1), current.Id, DeviceState.Execution, 1, null)
        ]);
        result = await statistics.GetStatisticsAsync(All);
        var refreshed = result.History[1];
        Assert.Equal(appointment.AddMinutes(-1), refreshed.FirstOpenedAt);
        Assert.Equal(TimeSpan.FromMinutes(-1), refreshed.Deviation);
        Assert.Equal(3, refreshed.RepeatedOpeningCount);
        Assert.Equal(new IntakeTotals(4, 1, 1, 1, 1), result.Summary);
    }

    [Fact]
    public async Task FiltersKeepFullCompositionAndSummaryExcludesUpcomingAndCancelled()
    {
        var (schedules, events, statistics) = await InitializeAsync();
        var cutoff = Day.AddDays(1);
        var finished = await InstallAsync(schedules,
            Entry(1, Day.AddHours(-1), new("Example B", 4)),
            Entry(2, Day, new(" Example A ", 2), new MedicationDose("Example B", 1)),
            Entry(3, cutoff.AddTicks(-1), new("example a", 1)),
            Entry(4, cutoff, new("Example A", 5)),
            Entry(5, cutoff.AddHours(1), new("Example A", 6)));
        await schedules.UpdateActualStatusAsync(finished.Entries[1].Id, ActualIntakeStatus.Taken);
        await schedules.UpdateActualStatusAsync(finished.Entries[2].Id, ActualIntakeStatus.NotTaken);
        await schedules.FinishScheduleAsync(finished.Id, cutoff);
        var current = await InstallAsync(schedules,
            Entry(1, Day.AddHours(12), new("Example A", 3)),
            Entry(2, DateTime.SpecifyKind(DateTime.Today.AddDays(7), DateTimeKind.Unspecified), new("Example A", 10)));
        var draft = await schedules.SaveDraftAsync(new Schedule
        {
            Entries = [Entry(1, Day, new("Example A", 50))]
        });
        await schedules.SetInstallationPendingAsync(draft, true);
        var draftEntry = (await schedules.GetDraftAsync())!.Entries[0];
        await Assert.ThrowsAsync<InvalidOperationException>(() => statistics.GetIntakeDetailsAsync(draftEntry.Id));
        await Assert.ThrowsAsync<InvalidOperationException>(() => statistics.GetIntakeDetailsAsync(long.MaxValue));

        var result = await statistics.GetStatisticsAsync(new(Day, cutoff.AddTicks(-1), finished.Id, " EXAMPLE A "));
        Assert.Equal(new IntakeTotals(2, 1, 1, 0, 0), result.Summary);
        Assert.Equal(2, result.History.Count);
        Assert.Equal(new[] { " Example A ", "Example B" }, result.History[0].Entry.Doses.Select(dose => dose.Name));
        var medication = Assert.Single(result.ByMedication);
        Assert.Equal("Example A", medication.MedicationName);
        Assert.Equal((3L, 2L, 1L, 0L), (medication.Planned, medication.Taken, medication.NotTaken, medication.Unknown));

        result = await statistics.GetStatisticsAsync(All);
        Assert.Equal(7, result.History.Count);
        Assert.Equal(new IntakeTotals(5, 1, 1, 0, 3), result.Summary);
        Assert.Equal(5, result.Daily.Sum(item => item.Planned));
        Assert.Equal(result.Daily.OrderBy(item => item.Date), result.Daily);
        Assert.True(result.History[^1].IsUpcoming);
        Assert.Equal(current.Id, result.History[^1].ScheduleId);
        Assert.Equal(ActualIntakeStatus.Cancelled, result.History[^2].Entry.ActualStatus);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            schedules.UpdateActualStatusAsync(finished.Entries[^1].Id, ActualIntakeStatus.Taken));
        Assert.Equal(11L, result.ByMedication.Single(item => item.MedicationName == "Example A").Planned);

        await events.SaveEventsAsync([
            new(1, DeviceEventType.CellOpened, cutoff.AddSeconds(-1), finished.Id, DeviceState.Execution, 5, null)
        ]);
        var corrected = await statistics.GetStatisticsAsync(All);
        Assert.Equal(new IntakeTotals(6, 1, 1, 1, 3), corrected.Summary);
        Assert.Equal(ActualIntakeStatus.Unknown, corrected.History[^2].Entry.ActualStatus);
    }

    [Fact]
    public async Task EmptyDatabaseReturnsEmptyStatistics()
    {
        var (_, _, statistics) = await InitializeAsync();
        var result = await statistics.GetStatisticsAsync(All);
        Assert.Equal(new IntakeTotals(0, 0, 0, 0, 0), result.Summary);
        Assert.Empty(result.History);
        Assert.Empty(result.Daily);
        Assert.Empty(result.ByMedication);
    }

    private async Task<(ScheduleStorage Schedules, EventStorage Events, StatisticsManager Statistics)> InitializeAsync()
    {
        var database = new LocalDatabase(Path.Combine(_directory.FullName, "client.db"));
        await database.InitializeAsync();
        var schedules = new ScheduleStorage(database);
        var events = new EventStorage(database);
        return (schedules, events, new StatisticsManager(schedules, events));
    }

    private static async Task<Schedule> InstallAsync(ScheduleStorage storage, params ScheduleEntry[] entries)
    {
        var id = await storage.SaveDraftAsync(new Schedule { Entries = entries.ToList() });
        await storage.ActivateScheduleAsync(id, null);
        return (await storage.GetCurrentScheduleAsync())!;
    }

    private static ScheduleEntry Entry(int cell, DateTime time, MedicationDose first, params MedicationDose[] others) =>
        new() { CellId = cell, AppointmentTime = time, Doses = [first, .. others] };

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _directory.Delete(recursive: true);
    }
}
