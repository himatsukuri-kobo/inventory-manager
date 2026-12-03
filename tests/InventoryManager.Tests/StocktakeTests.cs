using InventoryManager.Models;
using InventoryManager.Services;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Tests;

public class StocktakeTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly int _supplier;

    public StocktakeTests() => _supplier = _db.AddSupplier();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void 差異と差異金額を出す()
    {
        var row = new StocktakeRow { SystemStock = 10, UnitPrice = 230 };
        Assert.Null(row.Difference);
        row.Counted = 8;
        Assert.Equal(-2, row.Difference);
        Assert.Equal(-460, row.DifferenceAmount);
    }

    [Fact]
    public async Task 数えた品目のうち差のあるものだけ棚卸調整を記録する()
    {
        var a = _db.AddProduct("A", _supplier, stock: 10, reorderPoint: 0, price: 100);
        var b = _db.AddProduct("B", _supplier, stock: 5, reorderPoint: 0, price: 200);
        var c = _db.AddProduct("C", _supplier, stock: 7, reorderPoint: 0);
        var st = _db.Stocktake;
        var rows = await st.LoadAsync();
        rows.Single(r => r.ProductId == a).Counted = 8;  // −2
        rows.Single(r => r.ProductId == b).Counted = 5;  // 差なし
        // C は数えていない（空欄）

        var result = await st.ApplyAsync(rows, TestDb.Admin);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.Adjusted);
        Assert.Equal(1, result.Unchanged);
        Assert.Equal(-200, result.AmountDifference);
        Assert.Equal(8, _db.StockOf(a));
        Assert.Equal(5, _db.StockOf(b));
        Assert.Equal(7, _db.StockOf(c));
        await using var ctx = _db.CreateDbContext();
        var adj = await ctx.StockMovements.Where(m => m.Type == MovementType.Adjust && m.Note == "棚卸").SingleAsync();
        Assert.Equal(a, adj.ProductId);
        Assert.Equal(TestDb.Admin.Name, adj.Actor);
    }

    [Fact]
    public async Task 棚卸で発注点を下回ればアラートが出る()
    {
        var a = _db.AddProduct("A", _supplier, stock: 6, reorderPoint: 4);
        var rows = await _db.Stocktake.LoadAsync();
        rows[0].Counted = 2;
        await _db.Stocktake.ApplyAsync(rows, TestDb.Admin);
        await using var ctx = _db.CreateDbContext();
        Assert.True(await ctx.StockAlerts.AnyAsync(x => x.ProductId == a && x.ResolvedAt == null));
    }

    [Fact]
    public async Task マイナスの数は受け付けない()
    {
        var a = _db.AddProduct("A", _supplier, stock: 6);
        var rows = await _db.Stocktake.LoadAsync();
        rows[0].Counted = -1;
        var result = await _db.Stocktake.ApplyAsync(rows, TestDb.Admin);
        Assert.False(result.Succeeded);
        Assert.Equal(6, _db.StockOf(a));
    }
}
