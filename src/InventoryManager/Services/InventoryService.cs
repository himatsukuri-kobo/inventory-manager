using System.Data;
using InventoryManager.Data;
using InventoryManager.Models;
using InventoryManager.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace InventoryManager.Services;

public sealed record RecordRequest(int ProductId, MovementType Type, int Quantity, string? Note = null, int? PurchaseOrderId = null);

public sealed record RecordResult(bool Succeeded, string? Error, StockMovement? Movement = null, int StockAfter = 0, StockAlert? AlertCreated = null)
{
    public static RecordResult Fail(string error) => new(false, error);
}

/// <summary>
/// 入出庫の記録。在庫が合わなくならないように、次の3つを1つのトランザクションで行う。
/// 1. 商品の現在庫を、条件つきの UPDATE で増減する（出庫は「在庫が足りるときだけ」減らす。足りなければ0件更新で止まる）
/// 2. 入出庫の記録を残す（入荷なら、発注中の発注書に「届いた数」を付ける）
/// 3. 発注点アラートを出す／閉じる
/// SQLite の書き込みロック（BEGIN IMMEDIATE）の中で行うので、タブレット2台から同時に出庫しても在庫はマイナスにならない。
/// DB の CHECK 制約（Stock &gt;= 0）でも止める。
/// </summary>
public sealed class InventoryService(
    IDbContextFactory<AppDbContext> dbFactory,
    ShopClock clock,
    InventoryEvents events,
    NotificationDispatcher? dispatcher = null,
    IOptions<ShopOptions>? shop = null)
{
    public const int MaxQuantity = 100_000;

    public Task<RecordResult> RecordAsync(RecordRequest request, Actor actor, CancellationToken ct = default)
    {
        if (request.Type == MovementType.Adjust)
        {
            return Task.FromResult(RecordResult.Fail("棚卸調整は「棚卸」の画面から、数えた数を入れて記録します。"));
        }

        if (request.Quantity <= 0) return Task.FromResult(RecordResult.Fail("数量は1以上で入れてください。"));
        if (request.Quantity > MaxQuantity) return Task.FromResult(RecordResult.Fail("数量が大きすぎます。入れ間違いがないか確かめてください。"));
        if (request.Note is { Length: > 200 }) return Task.FromResult(RecordResult.Fail("メモは200文字以内で入れてください。"));
        if (!Permissions.CanRecord(actor, request.Type)) return Task.FromResult(RecordResult.Fail("この記録をする権限がありません。"));

        return ExecuteAsync(request.ProductId, request.Type, request.Quantity, null, actor, request.Note, request.PurchaseOrderId, ct);
    }

    /// <summary>棚卸調整: 数えた数（counted）に在庫を合わせる。差がなければ何も記録しない。管理者だけ。</summary>
    public Task<RecordResult> AdjustToCountAsync(int productId, int counted, Actor actor, string? note = null, CancellationToken ct = default)
    {
        if (!Permissions.CanRecord(actor, MovementType.Adjust)) return Task.FromResult(RecordResult.Fail("棚卸調整は管理者だけができます。"));
        if (counted < 0) return Task.FromResult(RecordResult.Fail("数えた数は0以上で入れてください。"));
        if (counted > MaxQuantity) return Task.FromResult(RecordResult.Fail("数えた数が大きすぎます。"));
        return ExecuteAsync(productId, MovementType.Adjust, null, counted, actor, note, null, ct);
    }

    private async Task<RecordResult> ExecuteAsync(int productId, MovementType type, int? quantity, int? counted, Actor actor, string? note, int? purchaseOrderId, CancellationToken ct)
    {
        var now = clock.Now;
        StockAlert? created = null;
        StockMovement movement;
        Product product;
        int stockAfter;

        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            // Serializable = SQLite の BEGIN IMMEDIATE（最初から書き込みロックを取る）。ほかの書き込みは終わるまで待つ
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);

            var found = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId, ct);
            if (found is null) return RecordResult.Fail("商品が見つかりません。");
            if (!found.IsActive) return RecordResult.Fail($"「{found.Name}」は使っていない（無効の）商品です。");
            product = found;

            int delta;
            if (type == MovementType.Adjust)
            {
                delta = counted!.Value - product.Stock;
                if (delta == 0) return new RecordResult(true, null, null, product.Stock);
                await db.Products.Where(p => p.Id == productId)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, counted.Value), ct);
            }
            else
            {
                delta = StockMath.SignedDelta(type, quantity!.Value);
                // 「在庫が足りるときだけ」減らす。足りなければ 0 件の更新になる
                var updated = await db.Products
                    .Where(p => p.Id == productId && p.Stock + delta >= 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, p => p.Stock + delta), ct);
                if (updated == 0)
                {
                    return RecordResult.Fail($"在庫が足りません。「{product.Name}」のいまの在庫は {product.Stock} {product.Unit} です。数え直したときは「棚卸」で合わせてください。");
                }
            }

            stockAfter = await db.Products.Where(p => p.Id == productId).Select(p => p.Stock).SingleAsync(ct);

            movement = new StockMovement
            {
                ProductId = productId,
                Type = type,
                Delta = delta,
                StockAfter = stockAfter,
                OccurredAt = now,
                Actor = actor.Name,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                PurchaseOrderId = purchaseOrderId,
            };
            db.StockMovements.Add(movement);

            if (type == MovementType.Receive)
            {
                movement.PurchaseOrderId = await AllocateReceiptAsync(db, productId, quantity!.Value, purchaseOrderId, now, ct);
            }

            created = await EvaluateAlertAsync(db, product.Id, product.IsActive, stockAfter, product.ReorderPoint, now, ct);

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        events.Publish(InventoryChange.Stock);
        if (created is not null)
        {
            await NotifyAlertAsync(created.Id, ct);
        }

        return new RecordResult(true, null, movement, stockAfter, created);
    }

    /// <summary>
    /// 入荷した数を、発注中の発注書の行に「届いた数」として付ける（指定の発注書 → 古い発注書の順）。
    /// 発注書の行が全部届いたら、その発注書を「入荷済み」にする。
    /// </summary>
    /// <returns>付けた発注書（最初の1つ）</returns>
    private static async Task<int?> AllocateReceiptAsync(AppDbContext db, int productId, int quantity, int? preferredOrderId, DateTime now, CancellationToken ct)
    {
        var lines = await db.PurchaseOrderLines
            .Include(l => l.PurchaseOrder!).ThenInclude(o => o.Lines)
            .Where(l => l.ProductId == productId && l.PurchaseOrder!.Status == PurchaseOrderStatus.Ordered && l.ReceivedQuantity < l.Quantity)
            .ToListAsync(ct);

        int? firstOrder = null;
        var remaining = quantity;
        foreach (var line in lines
                     .OrderBy(l => l.PurchaseOrderId == preferredOrderId ? 0 : 1)
                     .ThenBy(l => l.PurchaseOrder!.OrderedAt)
                     .ThenBy(l => l.Id))
        {
            if (remaining <= 0) break;
            var take = Math.Min(remaining, line.Remaining);
            line.ReceivedQuantity += take;
            remaining -= take;
            firstOrder ??= line.PurchaseOrderId;

            var order = line.PurchaseOrder!;
            if (order.Lines.All(l => l.ReceivedQuantity >= l.Quantity))
            {
                order.Status = PurchaseOrderStatus.Received;
                order.ReceivedAt = now;
            }
        }

        return firstOrder ?? preferredOrderId;
    }

    /// <summary>発注点アラートを出す／閉じる（呼び出し元の SaveChanges で保存される）。新しく出したアラートを返す。</summary>
    internal static async Task<StockAlert?> EvaluateAlertAsync(AppDbContext db, int productId, bool isActive, int stock, int reorderPoint, DateTime now, CancellationToken ct)
    {
        var open = await db.StockAlerts.FirstOrDefaultAsync(a => a.ProductId == productId && a.ResolvedAt == null, ct);
        switch (AlertRule.Decide(isActive, stock, reorderPoint, open is not null))
        {
            case AlertAction.Create:
                var alert = new StockAlert { ProductId = productId, CreatedAt = now, StockAtAlert = stock, ReorderPoint = reorderPoint };
                db.StockAlerts.Add(alert);
                return alert;
            case AlertAction.Resolve:
                open!.ResolvedAt = now;
                return null;
            default:
                return null;
        }
    }

    /// <summary>商品の発注点・有効/無効を変えたとき: アラートを出し直す／閉じる。</summary>
    public async Task ReevaluateAlertAsync(int productId, CancellationToken ct = default)
    {
        StockAlert? created;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var p = await db.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId, ct);
            if (p is null) return;
            created = await EvaluateAlertAsync(db, p.Id, p.IsActive, p.Stock, p.ReorderPoint, clock.Now, ct);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        events.Publish(InventoryChange.Stock);
        if (created is not null) await NotifyAlertAsync(created.Id, ct);
    }

    /// <summary>アラートを通知先（画面・メール・Slack・Chatwork）に出す。</summary>
    public async Task NotifyAlertAsync(int alertId, CancellationToken ct = default)
    {
        if (dispatcher is null) return;
        AlertMessage message;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            var alert = await db.StockAlerts.AsNoTracking().Include(a => a.Product!).ThenInclude(p => p.Supplier)
                .FirstAsync(a => a.Id == alertId, ct);
            var p = alert.Product!;
            var onOrder = await OnOrderAsync(db, p.Id, ct);
            message = new AlertMessage(
                alert.Id, p.Id, p.Name, p.Category, p.Unit,
                alert.StockAtAlert, alert.ReorderPoint,
                OrderPlanner.SuggestQuantity(alert.StockAtAlert, onOrder, p.TargetStock, p.OrderLot),
                p.Supplier?.Name ?? "",
                alert.CreatedAt,
                shop?.Value.Name ?? "カフェ こもれび");
        }

        await dispatcher.DispatchAsync(message, ct);
    }

    public static Task<int> OnOrderAsync(AppDbContext db, int productId, CancellationToken ct = default) =>
        db.PurchaseOrderLines
            .Where(l => l.ProductId == productId && l.PurchaseOrder!.Status == PurchaseOrderStatus.Ordered)
            .SumAsync(l => l.Quantity - l.ReceivedQuantity, ct);

    /// <summary>商品ごとの発注中の数（届いていない数）。</summary>
    public static async Task<Dictionary<int, int>> OnOrderByProductAsync(AppDbContext db, CancellationToken ct = default) =>
        await db.PurchaseOrderLines
            .Where(l => l.PurchaseOrder!.Status == PurchaseOrderStatus.Ordered && l.ReceivedQuantity < l.Quantity)
            .GroupBy(l => l.ProductId)
            .Select(g => new { g.Key, Qty = g.Sum(l => l.Quantity - l.ReceivedQuantity) })
            .ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
}
