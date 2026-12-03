using InventoryManager.Models;
using InventoryManager.Services;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Tests;

public class OrderServiceTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly int _beans;
    private readonly int _dairy;

    public OrderServiceTests()
    {
        _beans = _db.AddSupplier("まめのき珈琲", leadTimeDays: 3, sortOrder: 1);
        _dairy = _db.AddSupplier("みどり乳業", leadTimeDays: 1, sortOrder: 2);
    }

    public void Dispose() => _db.Dispose();

    [Fact]
    public async Task 発注済みにすると発注書ができ発注中の数として発注リストから外れる()
    {
        var blend = _db.AddProduct("ブレンド豆", _beans, stock: 1, reorderPoint: 4, target: 10, lot: 2, price: 3200);
        var orders = _db.Orders;
        var plan = await orders.GetPlanAsync();
        var line = Assert.Single(Assert.Single(plan).Lines);
        Assert.Equal(10, line.Quantity);

        var r = await orders.PlaceOrderAsync(_beans, [new OrderLineInput(blend, line.Quantity)], TestDb.Admin);

        Assert.True(r.Succeeded, r.Error);
        Assert.Equal("PO-20261208-01", r.Order!.Number);
        Assert.Equal(new DateOnly(2026, 12, 11), r.Order.ExpectedOn); // リードタイム 3 日
        Assert.Equal(32000, r.Order.Total);
        Assert.Empty(await orders.GetPlanAsync());
        await using var ctx = _db.CreateDbContext();
        Assert.Equal(10, await InventoryService.OnOrderAsync(ctx, blend));
    }

    [Fact]
    public async Task 発注番号はその日の通し番号()
    {
        var a = _db.AddProduct("A", _beans, stock: 0);
        var b = _db.AddProduct("B", _dairy, stock: 0);
        var r1 = await _db.Orders.PlaceOrderAsync(_beans, [new OrderLineInput(a, 1)], TestDb.Admin);
        var r2 = await _db.Orders.PlaceOrderAsync(_dairy, [new OrderLineInput(b, 1)], TestDb.Admin);
        Assert.Equal("PO-20261208-01", r1.Order!.Number);
        Assert.Equal("PO-20261208-02", r2.Order!.Number);
    }

    [Fact]
    public async Task ほかの仕入先の商品は同じ発注書に入れられない()
    {
        var milk = _db.AddProduct("牛乳", _dairy, stock: 0);
        var r = await _db.Orders.PlaceOrderAsync(_beans, [new OrderLineInput(milk, 6)], TestDb.Admin);
        Assert.False(r.Succeeded);
        Assert.Contains("まめのき珈琲 の商品ではありません", r.Error);
    }

    [Fact]
    public async Task 発注数が全部0なら発注書を作らない()
    {
        var milk = _db.AddProduct("牛乳", _dairy, stock: 0);
        var r = await _db.Orders.PlaceOrderAsync(_dairy, [new OrderLineInput(milk, 0)], TestDb.Admin);
        Assert.False(r.Succeeded);
    }

    [Fact]
    public async Task 発注書の入荷で在庫が増え発注書が閉じアラートも閉じる()
    {
        var milk = _db.AddProduct("牛乳", _dairy, stock: 13, reorderPoint: 12, target: 30, lot: 6);
        await _db.Inventory.RecordAsync(new RecordRequest(milk, MovementType.Use, 3), TestDb.Staff); // 10 → アラート
        var placed = await _db.Orders.PlaceOrderAsync(_dairy, [new OrderLineInput(milk, 24)], TestDb.Admin);

        var r = await _db.Orders.ReceiveAsync(placed.Order!.Id, TestDb.Staff);

        Assert.True(r.Succeeded, r.Error);
        Assert.Equal(PurchaseOrderStatus.Received, r.Order!.Status);
        Assert.Equal(TestDb.Now, r.Order.ReceivedAt);
        Assert.Equal(34, _db.StockOf(milk));
        await using var ctx = _db.CreateDbContext();
        Assert.Equal(0, await InventoryService.OnOrderAsync(ctx, milk));
        Assert.False(await ctx.StockAlerts.AnyAsync(a => a.ProductId == milk && a.ResolvedAt == null));
        var receipt = await ctx.StockMovements.Where(m => m.Type == MovementType.Receive).SingleAsync();
        Assert.Equal(placed.Order.Id, receipt.PurchaseOrderId);
    }

    [Fact]
    public async Task 一部だけ届いたら残りは発注中のまま()
    {
        var a = _db.AddProduct("A", _beans, stock: 0, reorderPoint: 2, target: 10);
        var b = _db.AddProduct("B", _beans, stock: 0, reorderPoint: 2, target: 10);
        var placed = (await _db.Orders.PlaceOrderAsync(_beans, [new OrderLineInput(a, 6), new OrderLineInput(b, 4)], TestDb.Admin)).Order!;
        var lineA = placed.Lines.Single(l => l.ProductId == a);
        var lineB = placed.Lines.Single(l => l.ProductId == b);

        var r = await _db.Orders.ReceiveAsync(placed.Id, TestDb.Admin, new Dictionary<int, int> { [lineA.Id] = 6, [lineB.Id] = 1 });

        Assert.Equal(PurchaseOrderStatus.Ordered, r.Order!.Status);
        Assert.Equal(3, r.Order.Lines.Single(l => l.ProductId == b).Remaining);
        Assert.Equal(6, _db.StockOf(a));
        Assert.Equal(1, _db.StockOf(b));
    }

    [Fact]
    public async Task 入出庫の画面で入荷しても古い発注書から届いた数が付き閉じる()
    {
        var beans = _db.AddProduct("豆", _beans, stock: 0, reorderPoint: 2, target: 10);
        var first = (await _db.Orders.PlaceOrderAsync(_beans, [new OrderLineInput(beans, 4)], TestDb.Admin)).Order!;
        _db.Time.UtcNow = _db.Time.UtcNow.AddHours(1);
        var second = (await _db.Orders.PlaceOrderAsync(_beans, [new OrderLineInput(beans, 4)], TestDb.Admin)).Order!;

        var r = await _db.Inventory.RecordAsync(new RecordRequest(beans, MovementType.Receive, 5), TestDb.Staff);

        Assert.Equal(first.Id, r.Movement!.PurchaseOrderId);
        Assert.Equal(PurchaseOrderStatus.Received, (await _db.Orders.GetAsync(first.Id))!.Status);
        var s = (await _db.Orders.GetAsync(second.Id))!;
        Assert.Equal(PurchaseOrderStatus.Ordered, s.Status);
        Assert.Equal(1, s.Lines.Single().ReceivedQuantity);
    }

    [Fact]
    public async Task 取り消すと発注中から外れて発注リストに戻る()
    {
        var a = _db.AddProduct("A", _beans, stock: 0, reorderPoint: 2, target: 6);
        var placed = (await _db.Orders.PlaceOrderAsync(_beans, [new OrderLineInput(a, 6)], TestDb.Admin)).Order!;
        Assert.Empty(await _db.Orders.GetPlanAsync());

        var r = await _db.Orders.CancelAsync(placed.Id, TestDb.Admin);

        Assert.True(r.Succeeded);
        Assert.Single(await _db.Orders.GetPlanAsync());
    }

    [Fact]
    public async Task 閉じた発注書はもう入荷できない()
    {
        var a = _db.AddProduct("A", _beans, stock: 0);
        var placed = (await _db.Orders.PlaceOrderAsync(_beans, [new OrderLineInput(a, 2)], TestDb.Admin)).Order!;
        await _db.Orders.ReceiveAsync(placed.Id, TestDb.Admin);
        var again = await _db.Orders.ReceiveAsync(placed.Id, TestDb.Admin);
        Assert.False(again.Succeeded);
        Assert.Equal(2, _db.StockOf(a));
    }
}
