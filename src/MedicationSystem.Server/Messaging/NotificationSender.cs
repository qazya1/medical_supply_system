using System.Security.Cryptography;
using System.Text;
using MedicationSystem.Server.Data;
using MedicationSystem.Server.Domain;
using Microsoft.EntityFrameworkCore;

namespace MedicationSystem.Server.Messaging;

public interface INotificationSender
{
    Task<Guid> EnqueueAsync(string stableKey, int recipientId, string type, string message,
        DateTimeOffset createdAt, CancellationToken ct = default);
    Task<bool> IsAcknowledgedAsync(Guid eventId, CancellationToken ct = default);
}

public interface INotificationQueue
{
    Task EnqueueAsync(Guid eventId, int recipientId, string type, string message,
        DateTimeOffset createdAt, CancellationToken ct = default);
    Task<bool> IsAcknowledgedAsync(Guid eventId, CancellationToken ct = default);
}

/// <summary>Queues an addressed event for delivery by the HTTP polling and ACK endpoints.</summary>
public sealed class HttpNotificationSender(INotificationQueue queue) : INotificationSender
{
    public async Task<Guid> EnqueueAsync(string stableKey, int recipientId, string type, string message,
        DateTimeOffset createdAt, CancellationToken ct = default)
    {
        var eventId = CreateEventId(stableKey, recipientId);
        await queue.EnqueueAsync(eventId, recipientId, type, message, createdAt, ct);
        return eventId;
    }

    public Task<bool> IsAcknowledgedAsync(Guid eventId, CancellationToken ct = default) =>
        queue.IsAcknowledgedAsync(eventId, ct);

    public static Guid CreateEventId(string stableKey, int recipientId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{stableKey}|recipient:{recipientId}"));
        return new Guid(hash.AsSpan(0, 16));
    }
}

/// <summary>Persists addressed HTTP-polling events and retains them until recipient ACK.</summary>
public sealed class SqlNotificationQueue(MedicalDbContext db) : INotificationQueue
{
    public async Task EnqueueAsync(Guid eventId, int recipientId, string type, string message,
        DateTimeOffset createdAt, CancellationToken ct = default)
    {
        if (!db.Notifications.Local.Any(x => x.EventId == eventId) && !await db.Notifications.AnyAsync(x => x.EventId == eventId, ct))
            db.Notifications.Add(new UserNotification { EventId = eventId, RecipientUserId = recipientId, Type = type, Message = message, CreatedAt = createdAt });
    }

    public Task<bool> IsAcknowledgedAsync(Guid eventId, CancellationToken ct = default) =>
        db.Notifications.AnyAsync(x => x.EventId == eventId && x.AcknowledgedAt != null, ct);

}
