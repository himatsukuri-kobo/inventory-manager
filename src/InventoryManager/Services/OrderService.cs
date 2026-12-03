using System.Data;
using System.Globalization;
using InventoryManager.Data;
using InventoryManager.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Services;

public sealed record OrderLineInput(int ProductId, int Quantity);

public sealed record OrderResult(bool Succeeded, string? Error, PurchaseOrder? Order = null)
{
    public static OrderResult Fail(string error) => new(false, error);
}

/// <summary>発注リスト（提案）・発注書・入荷。</summary>
public sealed class OrderService(IDbContextFactory<AppDbContext> dbFactory, ShopClock clock, InventoryService inventory, InventoryEvents events)
{
    /// <summary>有効な商品すべての、発注の計算に使う数字（発注中の数を含む）。</summary>
    public async Task<List<PlanItem>> LoadPlanItemsAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var onOrder = await InventoryService.OnOrderByProductAsync(db, ct);
        var products = await db.Products.AsNoTracking().Include(p => p.Supplier).Where(p => p.IsActive).ToListAsync(ct);
        return products.Select(p => ToPlanItem(p, onOrder.GetValueOrDefault(p.Id))).ToList();
    }

    public static PlanItem ToPlanItem(Product p, int onOrder) => new(
        p.Id, p.Name, p.Category, p.Unit, p.SupplierId, p.Supplier?.Name ?? "", p.Supplier?.SortOrder ?? 0,
        p.Stock, p.ReorderPoint, p.TargetStock, p.OrderLot, onOrder, p.UnitPrice, p.IsActive);

    /// <summary>発注リスト: 発注が必要なものを仕入先ごとに。</summary>
    public async Task<IReadOnlyList<SupplierGroup>> GetPlanAsync(CancellationToken ct = default) =>
        OrderPlanner.GroupBySupplier(await LoadPlanItemsAsync(ct));

    /// <summary>発注済みにする: 発注書を作り、各行の数を「発注中」にする。</summary>
    public async Task<OrderResult> PlaceOrderAsync(int supplierId, IReadOnlyList<OrderLineInput> lines, Actor actor, string? note = null, CancellationToken ct = default)
    {
        if (!Permissions.CanManage(actor)) return OrderResult.Fail("発注は管理者だけができます。");
        var wanted = lines.Where(l => l.Quantity > 0).ToList();
        if (wanted.Count == 0) return OrderResult.Fail("発注する商品がありません。発注数を1以上にしてください。");
        if (wanted.Any(l => l.Quantity > InventoryService.MaxQuantity)) return OrderResult.Fail("発注数が大きすぎます。");
        if (wanted.GroupBy(l => l.ProductId).Any(g => g.Count() > 1)) return OrderResult.Fail("同じ商品が2行あります。");

        PurchaseOrder order;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var supplier = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, ct);
            if (supplier is null) return OrderResult.Fail("仕入先が見つかりません。");

            var ids = wanted.Select(l => l.ProductId).ToList();
            var products = await db.Products.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
            foreach (var l in wanted)
            {
                if (!products.TryGetValue(l.ProductId, out var p)) return OrderResult.Fail("商品が見つかりません。");
                if (p.SupplierId != supplierId) return OrderResult.Fail($"「{p.Name}」は {supplier.Name} の商品ではありません。");
            }

            var now = clock.Now;
            var prefix = "PO-" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + "-";
            var todayCount = await db.PurchaseOrders.CountAsync(o => o.Number.StartsWith(prefix), ct);
            order = new PurchaseOrder
            {
                Number = prefix + (todayCount + 1).ToString("00", CultureInfo.InvariantCulture),
                SupplierId = supplierId,
                Supplier = supplier,
                Status = PurchaseOrderStatus.Ordered,
                OrderedAt = now,
                ExpectedOn = DateOnly.FromDateTime(now).AddDays(supplier.LeadTimeDays),
                OrderedBy = actor.Name,
                Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
                Lines = wanted.Select(l => new PurchaseOrderLine
                {
                    ProductId = l.ProductId,
                    Product = products[l.ProductId],
                    Quantity = l.Quantity,
                    UnitPrice = products[l.ProductId].UnitPrice,
                }).ToList(),
            };
            db.PurchaseOrders.Add(order);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        events.Publish(InventoryChange.Order);
        return new OrderResult(true, null, order);
    }

    /// <summary>
    /// 発注書の入荷: 届いた数を入荷として記録する（在庫が増え、発注中が減り、全部届いたら発注書が閉じる）。
    /// received を省くと、残りを全部届いたものとする。
    /// </summary>
    public async Task<OrderResult> ReceiveAsync(int orderId, Actor actor, IReadOnlyDictionary<int, int>? received = null, CancellationToken ct = default)
    {
        var order = await GetAsync(orderId, ct);
        if (order is null) return OrderResult.Fail("発注書が見つかりません。");
        if (order.Status != PurchaseOrderStatus.Ordered) return OrderResult.Fail("この発注書は、もう閉じています。");

        var errors = new List<string>();
        foreach (var line in order.Lines.Where(l => l.Remaining > 0))
        {
            var qty = received is null ? line.Remaining : received.GetValueOrDefault(line.Id);
            if (qty <= 0) continue;
            var r = await inventory.RecordAsync(new RecordRequest(line.ProductId, MovementType.Receive, qty, $"{order.Number} の入荷", order.Id), actor, ct);
            if (!r.Succeeded) errors.Add(r.Error!);
        }

        events.Publish(InventoryChange.Order);
        var after = await GetAsync(orderId, ct);
        return errors.Count == 0 ? new OrderResult(true, null, after) : new OrderResult(false, string.Join("\n", errors), after);
    }

    public async Task<OrderResult> CancelAsync(int orderId, Actor actor, CancellationToken ct = default)
    {
        if (!Permissions.CanManage(actor)) return OrderResult.Fail("取り消しは管理者だけができます。");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var order = await db.PurchaseOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
        if (order is null) return OrderResult.Fail("発注書が見つかりません。");
        if (order.Status != PurchaseOrderStatus.Ordered) return OrderResult.Fail("この発注書は、もう閉じています。");
        order.Status = PurchaseOrderStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        events.Publish(InventoryChange.Order);
        return new OrderResult(true, null, order);
    }

    public async Task<PurchaseOrder?> GetAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.PurchaseOrders.AsNoTracking()
            .Include(o => o.Supplier)
            .Include(o => o.Lines).ThenInclude(l => l.Product)
            .FirstOrDefaultAsync(o => o.Id == id, ct);
    }

    public async Task<List<PurchaseOrder>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var orders = await db.PurchaseOrders.AsNoTracking()
            .Include(o => o.Supplier)
            .Include(o => o.Lines).ThenInclude(l => l.Product)
            .ToListAsync(ct);
        return orders
            .OrderBy(o => o.Status == PurchaseOrderStatus.Ordered ? 0 : 1)
            .ThenByDescending(o => o.OrderedAt)
            .ToList();
    }

    public static string MethodName(OrderMethod m) => m switch
    {
        OrderMethod.Email => "メール",
        OrderMethod.Fax => "FAX",
        OrderMethod.Web => "Web",
        _ => m.ToString(),
    };

    public static string StatusName(PurchaseOrderStatus s) => s switch
    {
        PurchaseOrderStatus.Ordered => "発注中",
        PurchaseOrderStatus.Received => "入荷済み",
        PurchaseOrderStatus.Cancelled => "取り消し",
        _ => s.ToString(),
    };
}
