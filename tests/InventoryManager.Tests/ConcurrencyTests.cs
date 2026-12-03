using InventoryManager.Models;
using InventoryManager.Services;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Tests;

/// <summary>タブレット・PC から同時に記録されても、在庫が合わなくならないこと（ファイルの SQLite・別々の接続で）。</summary>
public class ConcurrencyTests : IDisposable
{
    private readonly TestDb _db = new(useFile: true);
    private readonly int _supplier;

    public ConcurrencyTests() => _supplier = _db.AddSupplier();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task 同時に20人が1個ずつ出庫しても在庫10ならちょうど10件だけ通る()
    {
        var id = _db.AddProduct("牛乳", _supplier, stock: 10, reorderPoint: 0);

        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() =>
            _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 1), new Actor($"スタッフ{i}", false)))));

        Assert.Equal(10, results.Count(r => r.Succeeded));
        Assert.Equal(10, results.Count(r => !r.Succeeded));
        Assert.Equal(0, _db.StockOf(id));
        Assert.Equal(0, _db.MovementSum(id));
    }

    [Fact]
    public async Task 入荷と出庫が同時に来ても在庫は記録の合計と一致する()
    {
        var id = _db.AddProduct("豆", _supplier, stock: 5, reorderPoint: 0);

        var tasks = Enumerable.Range(0, 30).Select(i => Task.Run(() =>
            _db.Inventory.RecordAsync(new RecordRequest(id, i % 3 == 0 ? MovementType.Receive : MovementType.Use, i % 3 == 0 ? 2 : 1), TestDb.Staff)));
        var results = await Task.WhenAll(tasks);

        var stock = _db.StockOf(id);
        Assert.True(stock >= 0);
        Assert.Equal(stock, _db.MovementSum(id));
        var expected = 5 + results.Where(r => r.Succeeded).Sum(r => r.Movement!.Delta);
        Assert.Equal(expected, stock);
    }

    [Fact]
    public async Task 同時に発注点を下回ってもアラートは1件だけ()
    {
        var id = _db.AddProduct("生クリーム", _supplier, stock: 12, reorderPoint: 10);

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 1), TestDb.Staff))));

        await using var ctx = _db.CreateDbContext();
        Assert.Equal(4, _db.StockOf(id));
        Assert.Equal(1, await ctx.StockAlerts.CountAsync(a => a.ProductId == id));
        Assert.Equal(4, await ctx.Notifications.CountAsync());
    }
}
