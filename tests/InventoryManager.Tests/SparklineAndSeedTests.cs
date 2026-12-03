using System.Xml.Linq;
using InventoryManager.Data;
using InventoryManager.Models;
using InventoryManager.Services;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Tests;

public class SparklineTests
{
    [Fact]
    public void 縦軸は0からで発注点の線と日ごとの点がある()
    {
        var values = new[] { 10, 8, 6, 4, 2, 0, 12, 11, 9, 7, 5, 3, 2, 1 };
        var pts = Sparkline.Points(values, 4, out var refY);

        Assert.Equal(14, pts.Length);
        Assert.Equal(pts[5].Y, pts.Max(p => p.Y));        // 0 がいちばん下
        Assert.Equal(pts[6].Y, pts.Min(p => p.Y));        // 12 がいちばん上
        Assert.True(refY > pts[6].Y && refY < pts[5].Y);

        var svg = XElement.Parse(Sparkline.Svg(values, 4, new DateOnly(2026, 11, 25), "袋", "ブレンド豆の在庫"));
        Assert.Equal("ブレンド豆の在庫", svg.Attribute("aria-label")!.Value);
        Assert.Single(svg.Elements("polyline"));
        var titles = svg.Descendants("title").Select(t => t.Value).ToList();
        Assert.Contains("発注点 4 袋", titles);
        Assert.Contains("11/25: 10 袋", titles);
        Assert.Contains("12/8: 1 袋", titles);
    }
}

/// <summary>サンプルデータのつじつま（在庫 = 記録の合計、要発注・発注中がある）。</summary>
public class SeedTests : IDisposable
{
    private readonly TestDb _db = new();

    public void Dispose() => _db.Dispose();

    [Theory]
    [InlineData(0, 20)]
    [InlineData(9, 0)]
    [InlineData(14, 30)]
    [InlineData(23, 50)]
    public async Task サンプルデータは起動した時刻によらず在庫と記録の合計が合い要発注と発注中がある(int hour, int minute)
    {
        var now = TestDb.Now.Date.AddHours(hour).AddMinutes(minute);
        await using (var ctx = _db.CreateDbContext())
        {
            await SeedData.SeedInventoryAsync(ctx, now);
        }

        await using var db = _db.CreateDbContext();
        var products = await db.Products.ToListAsync();
        Assert.InRange(products.Count, 25, 40);
        Assert.Equal(4, await db.Suppliers.CountAsync());
        var sums = await db.StockMovements.GroupBy(m => m.ProductId).Select(g => new { g.Key, Sum = g.Sum(m => m.Delta) }).ToDictionaryAsync(x => x.Key, x => x.Sum);
        Assert.All(products, p => Assert.Equal(p.Stock, sums[p.Id]));
        Assert.All(products, p => Assert.True(p.Stock >= 0));
        Assert.InRange(products.Count(p => p.Stock < p.ReorderPoint), 3, 15);
        Assert.True(await db.PurchaseOrders.AnyAsync(o => o.Status == PurchaseOrderStatus.Ordered));
        Assert.NotEmpty(OrderPlanner.GroupBySupplier(await _db.Orders.LoadPlanItemsAsync()));
        var first = await db.StockMovements.MinAsync(m => m.OccurredAt);
        Assert.Equal(now.Date.AddDays(-SeedData.Days), first.Date);
        Assert.True(await db.StockMovements.AllAsync(m => m.OccurredAt <= now));
        // 続いているアラートは、発注点を下回っている商品にだけ
        var open = await db.StockAlerts.Where(a => a.ResolvedAt == null).Select(a => a.ProductId).ToListAsync();
        Assert.Equal(products.Where(p => p.Stock < p.ReorderPoint).Select(p => p.Id).Order(), open.Order());
    }
}
