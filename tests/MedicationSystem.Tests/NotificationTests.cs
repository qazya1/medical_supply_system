using MedicationSystem.Server.Data;
using MedicationSystem.Server.Messaging;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace MedicationSystem.Tests;

public sealed class NotificationTests
{
    [Fact]
    public async Task EventIdsAreStablePerRecipientAndQueueDeduplicatesUntilAck()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<MedicalDbContext>().UseSqlite(connection).Options;
        await using var db = new MedicalDbContext(options);
        await db.Database.MigrateAsync();
        var queue = new SqlNotificationQueue(db);
        var sender = new HttpNotificationSender(queue);
        var created = DateTimeOffset.UtcNow;

        var nurseEvent = await sender.EnqueueAsync("loading-reminder:task-42", 12, "LOADING_REMINDER", "Загрузка", created);
        var repeated = await sender.EnqueueAsync("loading-reminder:task-42", 12, "LOADING_REMINDER", "Загрузка", created.AddSeconds(5));
        var patientEvent = await sender.EnqueueAsync("loading-reminder:task-42", 13, "LOADING_REMINDER", "Загрузка", created);
        await db.SaveChangesAsync();

        Assert.Equal(nurseEvent, repeated);
        Assert.NotEqual(nurseEvent, patientEvent);
        Assert.Equal(2, await db.Notifications.CountAsync());
        Assert.False(await sender.IsAcknowledgedAsync(nurseEvent));
        var notification = await db.Notifications.SingleAsync(x => x.EventId == nurseEvent);
        notification.AcknowledgedAt = created.AddMinutes(1);
        await db.SaveChangesAsync();
        Assert.True(await sender.IsAcknowledgedAsync(nurseEvent));

        await sender.EnqueueAsync("loading-reminder:task-42", 12, "LOADING_REMINDER", "Загрузка", created.AddMinutes(2));
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.Notifications.CountAsync());
        Assert.True(await sender.IsAcknowledgedAsync(nurseEvent));
    }
}
