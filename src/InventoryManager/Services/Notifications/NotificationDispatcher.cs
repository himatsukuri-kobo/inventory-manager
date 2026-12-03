using InventoryManager.Data;
using InventoryManager.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Services.Notifications;

/// <summary>
/// 発注点アラートを、有効な通知先すべてに出して、出した中身を DB に残す。
/// 1つの通知先で失敗しても、ほかの通知先と在庫の記録は止めない（失敗は記録に残す）。
/// </summary>
public sealed class NotificationDispatcher(
    IEnumerable<INotifier> notifiers,
    IDbContextFactory<AppDbContext> dbFactory,
    ShopClock clock,
    InventoryEvents events,
    ILogger<NotificationDispatcher> logger)
{
    public async Task<IReadOnlyList<Notification>> DispatchAsync(AlertMessage message, CancellationToken ct = default)
    {
        var results = new List<Notification>();
        foreach (var notifier in notifiers.Where(n => n.Enabled))
        {
            Notification n;
            try
            {
                n = await notifier.SendAsync(message, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "{Channel} への通知に失敗しました", notifier.Channel);
                n = new Notification { Channel = notifier.Channel, Status = NotificationStatus.Failed, Title = message.Title, Error = ex.Message };
            }

            n.CreatedAt = message.CreatedAt == default ? clock.Now : message.CreatedAt;
            n.AlertId = message.AlertId;
            n.ProductId = message.ProductId;
            results.Add(n);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        db.Notifications.AddRange(results);
        await db.SaveChangesAsync(ct);
        events.Publish(InventoryChange.Notified);
        return results;
    }
}
