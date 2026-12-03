using InventoryManager.Data;
using InventoryManager.Models;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Services;

/// <summary>在庫一覧の1行。</summary>
public sealed record StockRow(Product Product, int OnOrder)
{
    public bool NeedsOrder => Product.IsBelowReorderPoint;

    /// <summary>発注点を下回っているが、もう発注してある。</summary>
    public bool Covered => NeedsOrder && Product.Stock + OnOrder >= Product.ReorderPoint;

    public int StockValue => Product.Stock * Product.UnitPrice;
}

/// <summary>商品・仕入先の登録と、在庫一覧。</summary>
public sealed class CatalogService(IDbContextFactory<AppDbContext> dbFactory, InventoryService inventory, InventoryEvents events)
{
    public async Task<List<StockRow>> StockListAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var onOrder = await InventoryService.OnOrderByProductAsync(db, ct);
        var q = db.Products.AsNoTracking().Include(p => p.Supplier).AsQueryable();
        if (!includeInactive) q = q.Where(p => p.IsActive);
        var products = await q.ToListAsync(ct);
        return products
            .OrderBy(p => p.Category, StringComparer.Ordinal).ThenBy(p => p.SortOrder).ThenBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => new StockRow(p, onOrder.GetValueOrDefault(p.Id)))
            .ToList();
    }

    public async Task<Product?> GetProductAsync(int id, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Products.AsNoTracking().Include(p => p.Supplier).FirstOrDefaultAsync(p => p.Id == id, ct);
    }

    public async Task<List<Supplier>> SuppliersAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var list = await db.Suppliers.AsNoTracking().Include(s => s.Products).ToListAsync(ct);
        return list.OrderBy(s => s.SortOrder).ThenBy(s => s.Name, StringComparer.Ordinal).ToList();
    }

    public async Task<List<string>> CategoriesAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var list = await db.Products.AsNoTracking().Select(p => p.Category).Distinct().ToListAsync(ct);
        return list.OrderBy(c => c, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// 商品を登録・更新する。在庫の数はここでは変えない（入出庫か棚卸で変える）。
    /// 発注点・有効/無効が変わったら、アラートを出し直す。
    /// </summary>
    public async Task<(bool Ok, string? Error, int Id)> SaveProductAsync(Product input, Actor actor, CancellationToken ct = default)
    {
        if (!Permissions.CanManage(actor)) return (false, "商品の登録は管理者だけができます。", 0);
        var name = input.Name.Trim();
        if (name.Length == 0) return (false, "商品名を入れてください。", 0);
        if (input.TargetStock < input.ReorderPoint) return (false, "適正在庫は、発注点と同じかそれより多くしてください。", 0);

        int id;
        await using (var db = await dbFactory.CreateDbContextAsync(ct))
        {
            if (await db.Products.AnyAsync(p => p.Name == name && p.Id != input.Id, ct)) return (false, "同じ名前の商品があります。", 0);
            if (!await db.Suppliers.AnyAsync(s => s.Id == input.SupplierId, ct)) return (false, "仕入先を選んでください。", 0);

            Product p;
            if (input.Id == 0)
            {
                p = new Product { Stock = 0, SortOrder = await db.Products.CountAsync(ct) + 1 };
                db.Products.Add(p);
            }
            else
            {
                p = await db.Products.FirstOrDefaultAsync(x => x.Id == input.Id, ct) ?? throw new InvalidOperationException("商品が見つかりません。");
            }

            p.Name = name;
            p.Category = input.Category.Trim();
            p.Unit = input.Unit.Trim();
            p.SupplierId = input.SupplierId;
            p.ReorderPoint = input.ReorderPoint;
            p.TargetStock = input.TargetStock;
            p.OrderLot = Math.Max(1, input.OrderLot);
            p.UnitPrice = input.UnitPrice;
            p.IsActive = input.IsActive;
            await db.SaveChangesAsync(ct);
            id = p.Id;
        }

        await inventory.ReevaluateAlertAsync(id, ct);
        events.Publish(InventoryChange.Master);
        return (true, null, id);
    }

    public async Task<(bool Ok, string? Error)> SaveSupplierAsync(Supplier input, Actor actor, CancellationToken ct = default)
    {
        if (!Permissions.CanManage(actor)) return (false, "仕入先の登録は管理者だけができます。");
        if (string.IsNullOrWhiteSpace(input.Name)) return (false, "仕入先の名前を入れてください。");
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        Supplier s;
        if (input.Id == 0)
        {
            s = new Supplier { SortOrder = await db.Suppliers.CountAsync(ct) + 1 };
            db.Suppliers.Add(s);
        }
        else
        {
            s = await db.Suppliers.FirstOrDefaultAsync(x => x.Id == input.Id, ct) ?? throw new InvalidOperationException("仕入先が見つかりません。");
        }

        s.Name = input.Name.Trim();
        s.ContactName = input.ContactName?.Trim();
        s.Phone = input.Phone?.Trim();
        s.Fax = input.Fax?.Trim();
        s.Email = input.Email?.Trim();
        s.WebUrl = input.WebUrl?.Trim();
        s.OrderMethod = input.OrderMethod;
        s.LeadTimeDays = input.LeadTimeDays;
        s.Note = input.Note?.Trim();
        await db.SaveChangesAsync(ct);
        events.Publish(InventoryChange.Master);
        return (true, null);
    }
}
