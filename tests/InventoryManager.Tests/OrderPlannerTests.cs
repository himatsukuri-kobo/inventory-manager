using InventoryManager.Services;

namespace InventoryManager.Tests;

public class OrderPlannerTests
{
    [Theory]
    // 現在庫, 発注中, 適正在庫, ロット, 発注数
    [InlineData(2, 0, 10, 1, 8)]
    [InlineData(2, 0, 10, 4, 8)]     // 8 はちょうど 4 の倍数
    [InlineData(3, 0, 10, 4, 8)]     // 7 → 8 に切り上げ
    [InlineData(1, 0, 30, 6, 30)]    // 29 → 30
    [InlineData(9, 0, 30, 6, 24)]    // 21 → 24
    [InlineData(2, 5, 10, 1, 3)]     // 発注中の 5 を引く
    [InlineData(2, 5, 10, 2, 4)]     // 3 → 4
    [InlineData(2, 8, 10, 2, 0)]     // 発注中で足りている
    [InlineData(12, 0, 10, 1, 0)]    // 適正在庫より多い
    [InlineData(0, 0, 5, 0, 5)]      // ロット 0 は 1 として扱う
    public void 発注数は適正在庫から現在庫と発注中を引きロットに切り上げる(int stock, int onOrder, int target, int lot, int expected)
    {
        Assert.Equal(expected, OrderPlanner.SuggestQuantity(stock, onOrder, target, lot));
    }

    [Theory]
    [InlineData(7, 5, 10)]
    [InlineData(1, 5, 5)]
    [InlineData(10, 5, 10)]
    [InlineData(0, 5, 0)]
    [InlineData(-3, 5, 0)]
    public void 画面で直した数もロットの倍数にそろえる(int qty, int lot, int expected)
    {
        Assert.Equal(expected, OrderPlanner.RoundUpToLot(qty, lot));
    }

    private static PlanItem Item(int id, string name, int supplierId, string supplierName, int stock, int rp = 4, int target = 10, int lot = 1, int onOrder = 0, int price = 100, bool active = true, string category = "A", int supplierSort = 0)
        => new(id, name, category, "個", supplierId, supplierName, supplierSort, stock, rp, target, lot, onOrder, price, active);

    [Fact]
    public void 発注リストに載るのは在庫と発注中の合計が発注点を下回るもの()
    {
        Assert.True(OrderPlanner.NeedsOrder(Item(1, "a", 1, "x", stock: 3)));
        Assert.False(OrderPlanner.NeedsOrder(Item(1, "a", 1, "x", stock: 4)));            // ちょうど
        Assert.False(OrderPlanner.NeedsOrder(Item(1, "a", 1, "x", stock: 1, onOrder: 6))); // もう頼んである
        Assert.False(OrderPlanner.NeedsOrder(Item(1, "a", 1, "x", stock: 0, active: false)));
    }

    [Fact]
    public void 仕入先ごとにまとめて並べ合計を出す()
    {
        var items = new[]
        {
            Item(1, "牛乳", 2, "みどり乳業", stock: 1, target: 12, lot: 6, price: 230, category: "乳製品", supplierSort: 2),
            Item(2, "ブレンド豆", 1, "まめのき珈琲", stock: 1, target: 10, lot: 2, price: 3200, category: "豆", supplierSort: 1),
            Item(3, "バター", 2, "みどり乳業", stock: 0, target: 8, lot: 2, price: 1150, category: "乳製品", supplierSort: 2),
            Item(4, "深煎り", 1, "まめのき珈琲", stock: 9, category: "豆", supplierSort: 1),     // 足りている
            Item(5, "デカフェ", 1, "まめのき珈琲", stock: 1, target: 4, category: "豆", supplierSort: 1),
        };

        var groups = OrderPlanner.GroupBySupplier(items);

        Assert.Equal(["まめのき珈琲", "みどり乳業"], groups.Select(g => g.SupplierName).ToArray());
        Assert.Equal(["デカフェ", "ブレンド豆"], groups[0].Lines.Select(l => l.Item.Name).ToArray());
        Assert.Equal(["バター", "牛乳"], groups[1].Lines.Select(l => l.Item.Name).ToArray());
        // ブレンド豆 10−1=9 → 10袋、デカフェ 3 → 3袋
        Assert.Equal(10 * 3200 + 3 * 100, groups[0].Total);
        // 牛乳 11 → 12本、バター 8 → 8個
        Assert.Equal(12 * 230 + 8 * 1150, groups[1].Total);
    }

    [Fact]
    public void 発注が必要なものがなければ空()
    {
        Assert.Empty(OrderPlanner.GroupBySupplier([Item(1, "a", 1, "x", stock: 9)]));
    }
}
