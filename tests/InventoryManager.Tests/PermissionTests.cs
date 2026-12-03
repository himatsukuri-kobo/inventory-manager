using System.Reflection;
using InventoryManager.Models;
using InventoryManager.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

namespace InventoryManager.Tests;

/// <summary>役割ごとにできること（スタッフは入出庫の記録だけ）。</summary>
public class PermissionTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly int _supplier;

    public PermissionTests() => _supplier = _db.AddSupplier();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void スタッフが記録できるのは入荷と出庫と廃棄だけ()
    {
        Assert.Equal(
            [MovementType.Receive, MovementType.Use, MovementType.Sale, MovementType.Waste],
            Permissions.RecordableTypes(TestDb.Staff));
        Assert.Contains(MovementType.Adjust, Permissions.RecordableTypes(TestDb.Admin));
        Assert.False(Permissions.CanManage(TestDb.Staff));
        Assert.True(Permissions.CanManage(TestDb.Admin));
    }

    [Fact]
    public async Task スタッフは棚卸調整できない()
    {
        var id = _db.AddProduct("A", _supplier, stock: 5);
        var r = await _db.Inventory.AdjustToCountAsync(id, 2, TestDb.Staff);
        Assert.False(r.Succeeded);
        Assert.Equal(5, _db.StockOf(id));
    }

    [Fact]
    public async Task スタッフは発注も棚卸も商品の登録もできない()
    {
        var id = _db.AddProduct("A", _supplier, stock: 0);

        var order = await _db.Orders.PlaceOrderAsync(_supplier, [new OrderLineInput(id, 3)], TestDb.Staff);
        var stocktake = await _db.Stocktake.ApplyAsync([new StocktakeRow { ProductId = id, Counted = 3 }], TestDb.Staff);
        var product = await _db.Catalog.SaveProductAsync(new Product { Name = "新商品", Category = "x", Unit = "個", SupplierId = _supplier, TargetStock = 1 }, TestDb.Staff);
        var supplier = await _db.Catalog.SaveSupplierAsync(new Supplier { Name = "新しい仕入先" }, TestDb.Staff);

        Assert.False(order.Succeeded);
        Assert.False(stocktake.Succeeded);
        Assert.False(product.Ok);
        Assert.False(supplier.Ok);
        Assert.Equal(0, _db.StockOf(id));
    }

    private static IEnumerable<Type> RoutablePages() =>
        typeof(Program).Assembly.GetTypes().Where(t => t.GetCustomAttributes<RouteAttribute>().Any());

    private static string? Roles(Type t) => t.GetCustomAttribute<AuthorizeAttribute>()?.Roles;

    [Fact]
    public void 入出庫の画面は管理者とスタッフの両方が開ける()
    {
        var page = RoutablePages().Single(t => t.GetCustomAttributes<RouteAttribute>().Any(r => r.Template == "/movements"));
        Assert.Equal(Models.Roles.AdminOrStaff, Roles(page));
    }

    [Fact]
    public void ほかの業務画面は管理者だけ()
    {
        var open = new[] { "/movements", "/Account/Login", "/Account/AccessDenied", "/Error" };
        var pages = RoutablePages()
            .Where(t => !t.GetCustomAttributes<RouteAttribute>().Any(r => open.Contains(r.Template)))
            .ToList();

        Assert.NotEmpty(pages);
        Assert.All(pages, t => Assert.Equal(Models.Roles.Admin, Roles(t)));
    }
}
