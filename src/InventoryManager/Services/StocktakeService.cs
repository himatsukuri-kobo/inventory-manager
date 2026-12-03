using InventoryManager.Data;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Services;

/// <summary>棚卸の1行（帳簿の在庫と、数えた数）。</summary>
public sealed class StocktakeRow
{
    public int ProductId { get; init; }
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Unit { get; init; } = "";
    public int UnitPrice { get; init; }

    /// <summary>帳簿の在庫（入出庫の合計）。</summary>
    public int SystemStock { get; init; }

    /// <summary>数えた数。空なら「まだ数えていない」で、反映しない。</summary>
    public int? Counted { get; set; }

    public int? Difference => Counted is { } c ? c - SystemStock : null;

    public int? DifferenceAmount => Difference is { } d ? d * UnitPrice : null;
}

public sealed record StocktakeResult(int Adjusted, int Unchanged, int AmountDifference, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>棚卸: 数えた数をまとめて入れて、差異を棚卸調整として記録する。</summary>
public sealed class StocktakeService(IDbContextFactory<AppDbContext> dbFactory, InventoryService inventory)
{
    public async Task<List<StocktakeRow>> LoadAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var products = await db.Products.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        return products
            .OrderBy(p => p.Category, StringComparer.Ordinal).ThenBy(p => p.SortOrder).ThenBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => new StocktakeRow
            {
                ProductId = p.Id, Name = p.Name, Category = p.Category, Unit = p.Unit, UnitPrice = p.UnitPrice, SystemStock = p.Stock,
            })
            .ToList();
    }

    /// <summary>数えた数を入れた行だけ、差があれば棚卸調整を記録する。</summary>
    public async Task<StocktakeResult> ApplyAsync(IEnumerable<StocktakeRow> rows, Actor actor, CancellationToken ct = default)
    {
        if (!Permissions.CanManage(actor)) return new StocktakeResult(0, 0, 0, ["棚卸は管理者だけができます。"]);

        var adjusted = 0;
        var unchanged = 0;
        var amount = 0;
        var errors = new List<string>();
        foreach (var row in rows.Where(r => r.Counted is not null))
        {
            var r = await inventory.AdjustToCountAsync(row.ProductId, row.Counted!.Value, actor, "棚卸", ct);
            if (!r.Succeeded)
            {
                errors.Add($"{row.Name}: {r.Error}");
            }
            else if (r.Movement is null)
            {
                unchanged++;
            }
            else
            {
                adjusted++;
                amount += r.Movement.Delta * row.UnitPrice;
            }
        }

        return new StocktakeResult(adjusted, unchanged, amount, errors);
    }
}
