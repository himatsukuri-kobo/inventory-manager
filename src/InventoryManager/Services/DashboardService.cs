using InventoryManager.Data;
using InventoryManager.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Services;

public sealed record DashboardSummary(
    int NeedsOrderCount,
    int NotOrderedCount,
    int TodayReceiveCount,
    int TodayOutCount,
    int TodayWasteCount,
    int StockValue,
    int OpenOrderCount,
    int OpenOrderAmount,
    int ProductCount);

/// <summary>品目ごとの直近の在庫の推移。</summary>
public sealed record ItemTrend(Product Product, int OnOrder, DateOnly FirstDay, int[] Daily);

public sealed class DashboardService(IDbContextFactory<AppDbContext> dbFactory, ShopClock clock)
{
    public const int TrendDays = 14;

    public async Task<DashboardSummary> SummaryAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var products = await db.Products.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        var onOrder = await InventoryService.OnOrderByProductAsync(db, ct);
        var today = clock.Today.ToDateTime(TimeOnly.MinValue);
        var todays = await db.StockMovements.AsNoTracking().Where(m => m.OccurredAt >= today).Select(m => m.Type).ToListAsync(ct);
        var openOrders = await db.PurchaseOrders.AsNoTracking().Include(o => o.Lines)
            .Where(o => o.Status == PurchaseOrderStatus.Ordered).ToListAsync(ct);

        var below = products.Where(p => p.IsBelowReorderPoint).ToList();
        return new DashboardSummary(
            below.Count,
            below.Count(p => p.Stock + onOrder.GetValueOrDefault(p.Id) < p.ReorderPoint),
            todays.Count(t => t == MovementType.Receive),
            todays.Count(t => t is MovementType.Use or MovementType.Sale),
            todays.Count(t => t == MovementType.Waste),
            products.Sum(p => p.Stock * p.UnitPrice),
            openOrders.Count,
            openOrders.Sum(o => o.Lines.Sum(l => l.Remaining * l.UnitPrice)),
            products.Count);
    }

    /// <summary>要発注の品目（在庫が発注点に対して少ない順）の、直近14日の在庫の推移。</summary>
    public async Task<List<ItemTrend>> NeedsOrderTrendsAsync(int max = 12, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var onOrder = await InventoryService.OnOrderByProductAsync(db, ct);
        var products = (await db.Products.AsNoTracking().Include(p => p.Supplier).Where(p => p.IsActive && p.Stock < p.ReorderPoint).ToListAsync(ct))
            .OrderBy(p => (double)p.Stock / Math.Max(1, p.ReorderPoint))
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .Take(max)
            .ToList();
        return await TrendsAsync(db, products, onOrder, ct);
    }

    public async Task<ItemTrend?> TrendAsync(int productId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var p = await db.Products.AsNoTracking().Include(x => x.Supplier).FirstOrDefaultAsync(x => x.Id == productId, ct);
        if (p is null) return null;
        var onOrder = await InventoryService.OnOrderByProductAsync(db, ct);
        return (await TrendsAsync(db, [p], onOrder, ct)).Single();
    }

    private async Task<List<ItemTrend>> TrendsAsync(AppDbContext db, List<Product> products, Dictionary<int, int> onOrder, CancellationToken ct)
    {
        var today = clock.Today;
        var first = today.AddDays(-(TrendDays - 1));
        var from = first.ToDateTime(TimeOnly.MinValue);
        var ids = products.Select(p => p.Id).ToList();
        var moves = await db.StockMovements.AsNoTracking()
            .Where(m => ids.Contains(m.ProductId) && m.OccurredAt >= from)
            .Select(m => new { m.ProductId, m.OccurredAt, m.Delta })
            .ToListAsync(ct);
        var byProduct = moves.ToLookup(m => m.ProductId);
        return products
            .Select(p => new ItemTrend(p, onOrder.GetValueOrDefault(p.Id), first,
                StockMath.DailyClosingStock(p.Stock, byProduct[p.Id].Select(m => (m.OccurredAt, m.Delta)), today, TrendDays)))
            .ToList();
    }

    /// <summary>今日の入出庫（新しい順）。</summary>
    public async Task<List<StockMovement>> TodayMovementsAsync(int max = 12, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var today = clock.Today.ToDateTime(TimeOnly.MinValue);
        return await db.StockMovements.AsNoTracking().Include(m => m.Product)
            .Where(m => m.OccurredAt >= today)
            .OrderByDescending(m => m.Id)
            .Take(max)
            .ToListAsync(ct);
    }

    public async Task<List<StockMovement>> MovementsAsync(DateOnly from, DateOnly to, int? productId = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var f = from.ToDateTime(TimeOnly.MinValue);
        var t = to.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var q = db.StockMovements.AsNoTracking().Include(m => m.Product).Where(m => m.OccurredAt >= f && m.OccurredAt < t);
        if (productId is not null) q = q.Where(m => m.ProductId == productId);
        return await q.OrderByDescending(m => m.Id).Take(300).ToListAsync(ct);
    }
}

/// <summary>通知の一覧と既読。</summary>
public sealed class NotificationQuery(IDbContextFactory<AppDbContext> dbFactory, InventoryEvents events)
{
    public async Task<int> UnreadCountAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Notifications.CountAsync(n => n.Channel == NotificationChannel.InApp && !n.IsRead, ct);
    }

    public async Task<List<Notification>> ListAsync(NotificationChannel channel, int max = 100, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Notifications.AsNoTracking().Where(n => n.Channel == channel)
            .OrderByDescending(n => n.Id).Take(max).ToListAsync(ct);
    }

    public async Task<Dictionary<NotificationChannel, int>> CountsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Notifications.GroupBy(n => n.Channel).Select(g => new { g.Key, C = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.C, ct);
    }

    public async Task MarkAllReadAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await db.Notifications.Where(n => n.Channel == NotificationChannel.InApp && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), ct);
        events.Publish(InventoryChange.Notified);
    }

    public async Task<List<StockAlert>> OpenAlertsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.StockAlerts.AsNoTracking().Include(a => a.Product)
            .Where(a => a.ResolvedAt == null).OrderByDescending(a => a.CreatedAt).ToListAsync(ct);
    }
}
