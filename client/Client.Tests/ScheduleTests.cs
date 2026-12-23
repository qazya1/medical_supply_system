using Client.Core;
using Client.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Client.Tests;

public sealed class ScheduleTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("medsys-schedule-");
    private readonly DateTime _first = DateTime.SpecifyKind(DateTime.Today.AddDays(2).AddHours(8), DateTimeKind.Unspecified);

    [Fact]
    public async Task ValidDraftKeepsEntryAndDoseOrderWhenReopenedAndEdited()
    {
        var database = await InitializeAsync(3);
        var manager = CreateManager(database);
        var draft = Draft(
            Entry(_first, new(" Z ", 2), new("A", 1), new("A", 1)),
            Entry(_first, new MedicationDose("B", 3)),
            Entry(_first.AddHours(1), new MedicationDose("C", 4)));

        Assert.Empty((await manager.ValidateDraftAsync(draft)).Errors);
        var id = await manager.SaveScheduleAndPlanAsync(draft);
        var reopened = CreateManager(OpenDatabase());
        var saved = Assert.IsType<Schedule>(await reopened.GetDraftAsync());

        Assert.Equal(id, saved.Id);
        Assert.Equal(ScheduleLifecycle.Draft, saved.Status);
        Assert.Null(await reopened.GetCurrentScheduleAsync());
        Assert.Equal([1, 2, 3], saved.Entries.Select(entry => entry.CellId));
        Assert.Equal(draft.Entries.Select(entry => entry.AppointmentTime),
            saved.Entries.Select(entry => entry.AppointmentTime));
        Assert.Equal([new("Z", 2), new("A", 1), new("A", 1)], saved.Entries[0].Doses);

        saved.Entries.Reverse();
        foreach (var entry in saved.Entries)
        {
            entry.AppointmentTime = _first;
        }

        Assert.Equal(id, await reopened.SaveScheduleAndPlanAsync(saved));
        var edited = Assert.IsType<Schedule>(await manager.GetDraftAsync());
        Assert.Equal(["C", "B", "Z"], edited.Entries.Select(entry => entry.Doses[0].Name));
        Assert.Equal([1, 2, 3], edited.Entries.Select(entry => entry.CellId));
    }

    [Fact]
    public async Task InvalidInputAndFailedReplacementKeepPreviousDraft()
    {
        var database = await InitializeAsync(1);
        var manager = CreateManager(database);
        var id = await manager.SaveScheduleAndPlanAsync(Draft(Entry(_first, new MedicationDose("Original", 1))));
        var oversized = Draft(Entry(_first, new MedicationDose("A", 1)), Entry(_first, new MedicationDose("B", 1)));
        var invalid = Draft(Entry(DateTime.UtcNow.AddDays(-1), new MedicationDose("  ", 0)));

        Assert.NotEmpty((await manager.ValidateDraftAsync(oversized)).Errors);
        Assert.True((await manager.ValidateDraftAsync(invalid)).Errors.Count >= 3);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.SaveScheduleAndPlanAsync(invalid));

        // A database CHECK fails after the existing draft has been removed in the transaction.
        var storage = new ScheduleStorage(database);
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            storage.SaveDraftAsync(Draft(Entry(_first, new MedicationDose("Rejected", 0)))));

        var preserved = Assert.IsType<Schedule>(await manager.GetDraftAsync());
        Assert.Equal(id, preserved.Id);
        Assert.Equal("Original", Assert.Single(Assert.Single(preserved.Entries).Doses).Name);
        var replacement = await manager.SaveScheduleAndPlanAsync(Draft(Entry(_first, new MedicationDose("New", 1))));
        Assert.True(replacement > id);
    }

    [Fact]
    public async Task ActiveScheduleIsIsolatedFromDraftAndOnlyItsFactIsUpdated()
    {
        var database = await InitializeAsync(2);
        var manager = CreateManager(database);
        var id = await manager.SaveScheduleAndPlanAsync(Draft(Entry(_first, new MedicationDose("Original", 1))));
        await using (var context = database.CreateContext())
        {
            await context.Set<Schedule>().Where(schedule => schedule.Id == id)
                .ExecuteUpdateAsync(setters => setters.SetProperty(schedule => schedule.Status, ScheduleLifecycle.Active));
        }

        var active = Assert.IsType<Schedule>(await manager.GetCurrentScheduleAsync());
        var activeEntry = Assert.Single(active.Entries);
        await manager.UpdateActualStatusAsync(activeEntry.Id, ActualIntakeStatus.Taken);

        var copy = await manager.CreateDraft(id);
        var copyEntry = Assert.Single(copy.Entries);
        Assert.Equal(0, copy.Id);
        Assert.Equal(0, copyEntry.Id);
        Assert.Equal(ActualIntakeStatus.Unknown, copyEntry.ActualStatus);
        Assert.Null(copyEntry.CellId);
        copyEntry.Doses[0] = new MedicationDose("Changed", 2);
        Assert.True(await manager.SaveScheduleAndPlanAsync(copy) > id);

        var persisted = Assert.IsType<Schedule>(await manager.GetCurrentScheduleAsync());
        var persistedEntry = Assert.Single(persisted.Entries);
        Assert.Equal(id, persisted.Id);
        Assert.Equal(activeEntry.AppointmentTime, persistedEntry.AppointmentTime);
        Assert.Equal(activeEntry.CellId, persistedEntry.CellId);
        Assert.Equal(activeEntry.Doses, persistedEntry.Doses);
        Assert.Equal(ActualIntakeStatus.Taken, persistedEntry.ActualStatus);

        var draft = Assert.IsType<Schedule>(await manager.GetDraftAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            manager.UpdateActualStatusAsync(draft.Entries[0].Id, ActualIntakeStatus.Taken));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            manager.UpdateActualStatusAsync(activeEntry.Id, ActualIntakeStatus.Cancelled));
    }

    [Fact]
    public async Task TemplateOffsetsAndDoseOrderSurviveReopenAndDeletionIsIndependent()
    {
        var database = await InitializeAsync(3);
        var manager = CreateManager(database);
        var id = await manager.SaveScheduleAndPlanAsync(Draft(
            Entry(_first, new("B", 2), new("A", 1)),
            Entry(_first.AddHours(12), new MedicationDose("C", 3)),
            Entry(_first.AddDays(1).AddHours(1), new MedicationDose("D", 1))));
        await manager.SaveTemplateAsync("  Example  ", id);

        var reopened = CreateManager(OpenDatabase());
        var template = Assert.Single(await reopened.GetTemplatesAsync());
        Assert.Equal("Example", template.Name);
        Assert.Equal([0, 0, 1], template.Entries.Select(entry => entry.DayOffset));
        Assert.Equal([new("B", 2), new("A", 1)], template.Entries[0].Doses);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reopened.ApplyTemplateAsync(template.Id, _first.AddDays(-10)));

        var newDate = _first.Date.AddDays(4);
        var applied = await reopened.ApplyTemplateAsync(template.Id, newDate);
        Assert.Equal(0, applied.Id);
        Assert.Equal([newDate.AddHours(8), newDate.AddHours(20), newDate.AddDays(1).AddHours(9)],
            applied.Entries.Select(entry => entry.AppointmentTime));
        Assert.Equal(id, (await reopened.GetDraftAsync())?.Id);
        var appliedId = await reopened.SaveScheduleAndPlanAsync(applied);
        await reopened.DeleteTemplateAsync(template.Id);

        Assert.Empty(await reopened.GetTemplatesAsync());
        Assert.Equal(appliedId, (await reopened.GetDraftAsync())?.Id);
    }

    private LocalDatabase OpenDatabase() => new(Path.Combine(_directory.FullName, "client.db"));

    private async Task<LocalDatabase> InitializeAsync(int cells)
    {
        var database = OpenDatabase();
        await database.InitializeAsync();
        await Device(database).SaveCellCountAsync(cells);
        return database;
    }

    private static ScheduleManager CreateManager(LocalDatabase database) =>
        new(new ScheduleStorage(database), new TemplateStorage(database), Device(database));

    private static DeviceStorage Device(LocalDatabase database) =>
        new(database, _ => throw new NotSupportedException(), _ => throw new NotSupportedException());

    private static Schedule Draft(params ScheduleEntry[] entries) => new() { Entries = [.. entries] };

    private static ScheduleEntry Entry(DateTime time, params MedicationDose[] doses) =>
        new() { AppointmentTime = time, Doses = [.. doses] };

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        _directory.Delete(recursive: true);
    }
}
