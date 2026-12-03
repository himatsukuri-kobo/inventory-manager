using InventoryManager.Models;
using InventoryManager.Services;

namespace InventoryManager.Tests;

public class StockMathTests
{
    [Theory]
    [InlineData(MovementType.Receive, 5, 5)]
    [InlineData(MovementType.Use, 2, -2)]
    [InlineData(MovementType.Sale, 3, -3)]
    [InlineData(MovementType.Waste, 1, -1)]
    public void 種類ごとに在庫の増減の向きが決まる(MovementType type, int qty, int expected)
    {
        Assert.Equal(expected, StockMath.SignedDelta(type, qty));
    }

    [Fact]
    public void 棚卸調整は数量からは計算しない()
    {
        Assert.Throws<ArgumentException>(() => StockMath.SignedDelta(MovementType.Adjust, 3));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void 数量は1以上でないといけない(int qty)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => StockMath.SignedDelta(MovementType.Use, qty));
    }

    [Fact]
    public void 在庫は記録の合計()
    {
        var moves = new[] { 10, -3, -2, 6, -1 }.Select(d => new StockMovement { Delta = d });
        Assert.Equal(10, StockMath.Sum(moves));
    }

    [Theory]
    [InlineData(3, -3, false)]
    [InlineData(3, -4, true)]
    [InlineData(0, 5, false)]
    public void マイナスになるかどうか(int stock, int delta, bool expected)
    {
        Assert.Equal(expected, StockMath.WouldGoNegative(stock, delta));
    }

    [Fact]
    public void 日ごとの終わりの在庫を今の在庫から戻して出す()
    {
        var today = new DateOnly(2026, 12, 8);
        // 12/6 に +10、12/7 に -3 と -2、12/8 に -1 → 今は 4
        var moves = new (DateTime, int)[]
        {
            (new DateTime(2026, 12, 6, 10, 0, 0), 10),
            (new DateTime(2026, 12, 7, 9, 0, 0), -3),
            (new DateTime(2026, 12, 7, 15, 0, 0), -2),
            (new DateTime(2026, 12, 8, 8, 0, 0), -1),
        };

        var daily = StockMath.DailyClosingStock(4, moves, today, 4);

        // 12/5 の終わり: 0、12/6: 10、12/7: 5、12/8（今日）: 4
        Assert.Equal([0, 10, 5, 4], daily);
    }

    [Fact]
    public void 記録のない期間は同じ在庫が続く()
    {
        var daily = StockMath.DailyClosingStock(7, [], new DateOnly(2026, 12, 8), 14);
        Assert.Equal(14, daily.Length);
        Assert.All(daily, v => Assert.Equal(7, v));
    }
}
