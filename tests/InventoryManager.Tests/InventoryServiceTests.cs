using InventoryManager.Models;
using InventoryManager.Services;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Tests;

public class InventoryServiceTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly int _supplier;

    public InventoryServiceTests() => _supplier = _db.AddSupplier();

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task 入荷で在庫が増え記録が残る()
    {
        var id = _db.AddProduct("牛乳", _supplier, stock: 5);

        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Receive, 6, "朝の配達"), TestDb.Staff);

        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(11, r.StockAfter);
        Assert.Equal(11, _db.StockOf(id));
        Assert.Equal(6, r.Movement!.Delta);
        Assert.Equal(11, r.Movement.StockAfter);
        Assert.Equal(TestDb.Staff.Name, r.Movement.Actor);
        Assert.Equal(TestDb.Now, r.Movement.OccurredAt);
        Assert.Equal("朝の配達", r.Movement.Note);
    }

    [Theory]
    [InlineData(MovementType.Use)]
    [InlineData(MovementType.Sale)]
    [InlineData(MovementType.Waste)]
    public async Task 出庫と廃棄で在庫が減る(MovementType type)
    {
        var id = _db.AddProduct("豆", _supplier, stock: 8, reorderPoint: 0);

        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, type, 3), TestDb.Staff);

        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(5, _db.StockOf(id));
        Assert.Equal(-3, r.Movement!.Delta);
    }

    [Fact]
    public async Task 在庫より多くは出庫できず在庫も記録も変わらない()
    {
        var id = _db.AddProduct("生クリーム", _supplier, stock: 2);

        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 3), TestDb.Staff);

        Assert.False(r.Succeeded);
        Assert.Contains("在庫が足りません", r.Error);
        Assert.Contains("2 個", r.Error);
        Assert.Equal(2, _db.StockOf(id));
        await using var ctx = _db.CreateDbContext();
        Assert.Equal(1, await ctx.StockMovements.CountAsync(m => m.ProductId == id)); // 開始時の記録だけ
    }

    [Fact]
    public async Task 廃棄でもマイナスにはならない()
    {
        var id = _db.AddProduct("卵", _supplier, stock: 1);
        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Waste, 2), TestDb.Admin);
        Assert.False(r.Succeeded);
        Assert.Equal(1, _db.StockOf(id));
    }

    [Fact]
    public async Task 在庫ちょうどの出庫で0になる()
    {
        var id = _db.AddProduct("パン", _supplier, stock: 4, reorderPoint: 0);
        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 4), TestDb.Staff);
        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(0, _db.StockOf(id));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    [InlineData(InventoryService.MaxQuantity + 1)]
    public async Task 数量がおかしいときは記録しない(int qty)
    {
        var id = _db.AddProduct("砂糖", _supplier, stock: 5);
        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Receive, qty), TestDb.Admin);
        Assert.False(r.Succeeded);
        Assert.Equal(5, _db.StockOf(id));
    }

    [Fact]
    public async Task 使っていない商品には記録できない()
    {
        var id = _db.AddProduct("旧メニュー用", _supplier, stock: 5, active: false);
        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 1), TestDb.Admin);
        Assert.False(r.Succeeded);
        Assert.Contains("無効", r.Error);
    }

    [Fact]
    public async Task 棚卸調整は数えた数に合わせる_減る場合も増える場合も()
    {
        var id = _db.AddProduct("フィルター", _supplier, stock: 7, reorderPoint: 0);

        var down = await _db.Inventory.AdjustToCountAsync(id, 4, TestDb.Admin);
        Assert.True(down.Succeeded, down.Error);
        Assert.Equal(-3, down.Movement!.Delta);
        Assert.Equal(4, _db.StockOf(id));

        var up = await _db.Inventory.AdjustToCountAsync(id, 9, TestDb.Admin);
        Assert.Equal(5, up.Movement!.Delta);
        Assert.Equal(9, _db.StockOf(id));
        Assert.Equal(MovementType.Adjust, up.Movement.Type);
    }

    [Fact]
    public async Task 棚卸で差がなければ何も記録しない()
    {
        var id = _db.AddProduct("ナプキン", _supplier, stock: 6);
        var r = await _db.Inventory.AdjustToCountAsync(id, 6, TestDb.Admin);
        Assert.True(r.Succeeded);
        Assert.Null(r.Movement);
        await using var ctx = _db.CreateDbContext();
        Assert.Equal(1, await ctx.StockMovements.CountAsync(m => m.ProductId == id));
    }

    [Fact]
    public async Task 棚卸調整は入出庫の画面からは記録できない()
    {
        var id = _db.AddProduct("カップ", _supplier, stock: 6);
        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Adjust, 3), TestDb.Admin);
        Assert.False(r.Succeeded);
        Assert.Equal(6, _db.StockOf(id));
    }

    [Fact]
    public async Task いろいろ記録しても在庫は記録の合計と一致する()
    {
        var id = _db.AddProduct("ブレンド豆", _supplier, stock: 10, reorderPoint: 3, target: 12);
        var inv = _db.Inventory;
        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 4), TestDb.Staff);
        await inv.RecordAsync(new RecordRequest(id, MovementType.Sale, 2), TestDb.Staff);
        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 9), TestDb.Staff); // 足りないので記録されない
        await inv.RecordAsync(new RecordRequest(id, MovementType.Receive, 6), TestDb.Staff);
        await inv.RecordAsync(new RecordRequest(id, MovementType.Waste, 1), TestDb.Staff);
        await inv.AdjustToCountAsync(id, 8, TestDb.Admin);

        Assert.Equal(8, _db.StockOf(id));
        Assert.Equal(_db.StockOf(id), _db.MovementSum(id));
    }

    [Fact]
    public async Task DBの制約でもマイナス在庫は入らない()
    {
        var id = _db.AddProduct("制約テスト", _supplier, stock: 1);
        await using var ctx = _db.CreateDbContext();
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() =>
            ctx.Products.Where(p => p.Id == id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Stock, -1)));
    }

    [Fact]
    public async Task 記録すると開いている画面に知らせる()
    {
        var id = _db.AddProduct("イベント", _supplier, stock: 5, reorderPoint: 0);
        var changes = new List<InventoryChange>();
        _db.Events.Changed += changes.Add;

        await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 1), TestDb.Staff);

        Assert.Contains(InventoryChange.Stock, changes);
    }
}
