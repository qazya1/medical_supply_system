using Client.Core;
using Client.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Client.Tests;

public sealed class ScheduleTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("medsys-schedule-");
    private readonly DateTime _first = DateTime.SpecifyKind(DateTime.Today.AddDays(2).AddHours(8), DateTimeKind.Unspecified);

    /// <summary>
    /// T-04. UC-02. Сохранение и повторное редактирование плана.
    /// Клиент с тремя ячейками сохраняет черновик с совпадающими сроками
    /// и повторяющимися дозами, открывает ту же SQLite и меняет порядок порций.
    /// Черновик сохраняет идентификатор, порядок доз и назначенные по порядку
    /// номера ячеек. После правки номера соответствуют новому порядку порций.
    /// </summary>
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
