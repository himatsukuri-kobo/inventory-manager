using InventoryManager.Models;

namespace InventoryManager.Services;

/// <summary>在庫の計算（DB を使わない）。</summary>
public static class StockMath
{
    /// <summary>種類と数量から、在庫の増減を出す。入荷は +、出庫・廃棄は −。棚卸調整は数えた数との差なので、ここでは扱わない。</summary>
    public static int SignedDelta(MovementType type, int quantity)
    {
        if (quantity <= 0) throw new ArgumentOutOfRangeException(nameof(quantity), "数量は1以上です。");
        return type switch
        {
            MovementType.Receive => quantity,
            MovementType.Use or MovementType.Sale or MovementType.Waste => -quantity,
            _ => throw new ArgumentException("棚卸調整は数えた数との差で記録します。", nameof(type)),
        };
    }

    /// <summary>入出庫の記録を合計した在庫（在庫の正しい値）。</summary>
    public static int Sum(IEnumerable<StockMovement> movements) => movements.Sum(m => m.Delta);

    /// <summary>その記録をすると在庫がマイナスになるか。棚卸調整は「数えた数に合わせる」ので対象外。</summary>
    public static bool WouldGoNegative(int stock, int delta) => stock + delta < 0;

    /// <summary>
    /// 直近 days 日の「その日の終わりの在庫」を古い順に返す（最後が今日）。
    /// いまの在庫から、新しい日の入出庫を順に戻していく。
    /// </summary>
    public static int[] DailyClosingStock(int currentStock, IEnumerable<(DateTime At, int Delta)> movements, DateOnly today, int days)
    {
        if (days <= 0) return [];
        var byDay = movements
            .GroupBy(m => DateOnly.FromDateTime(m.At))
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Delta));

        var result = new int[days];
        var stock = currentStock;
        // 今日より後の記録（時計がずれたとき）は、今日の終わりに含める
        stock -= byDay.Where(kv => kv.Key > today).Sum(kv => kv.Value);
        for (var i = days - 1; i >= 0; i--)
        {
            var day = today.AddDays(i - (days - 1));
            result[i] = stock;
            stock -= byDay.GetValueOrDefault(day);
        }

        return result;
    }

    public static string TypeName(MovementType type) => type switch
    {
        MovementType.Receive => "入荷",
        MovementType.Use => "使用",
        MovementType.Sale => "販売",
        MovementType.Waste => "廃棄",
        MovementType.Adjust => "棚卸調整",
        _ => type.ToString(),
    };

    /// <summary>画面の見出し用（出庫は「出庫（使用）」のように）。</summary>
    public static string TypeLongName(MovementType type) => type switch
    {
        MovementType.Use => "出庫（使用）",
        MovementType.Sale => "出庫（販売）",
        _ => TypeName(type),
    };
}

/// <summary>だれが記録しているか（担当名と、管理者かどうか）。</summary>
public sealed record Actor(string Name, bool IsAdmin)
{
    public static Actor System { get; } = new("システム", true);
}

/// <summary>役割ごとにできること。画面の出し分けと、サービスの中の確認の両方で使う。</summary>
public static class Permissions
{
    /// <summary>スタッフは入荷・出庫・廃棄だけ。棚卸調整（在庫を数えた数に合わせる）は管理者だけ。</summary>
    public static bool CanRecord(Actor actor, MovementType type) => type != MovementType.Adjust || actor.IsAdmin;

    public static IReadOnlyList<MovementType> RecordableTypes(Actor actor) =>
        Enum.GetValues<MovementType>().Where(t => CanRecord(actor, t)).ToList();

    /// <summary>商品・仕入先の登録、発注、棚卸、通知の設定は管理者だけ。</summary>
    public static bool CanManage(Actor actor) => actor.IsAdmin;
}
