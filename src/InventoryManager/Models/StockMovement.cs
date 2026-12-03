namespace InventoryManager.Models;

/// <summary>入出庫の種類。</summary>
public enum MovementType
{
    /// <summary>入荷（増える）</summary>
    Receive = 0,

    /// <summary>出庫・使用（お店で使った）</summary>
    Use = 1,

    /// <summary>出庫・販売（物販で売った）</summary>
    Sale = 2,

    /// <summary>廃棄（期限切れ・破損）</summary>
    Waste = 3,

    /// <summary>棚卸調整（数えた数に合わせる。増えることも減ることもある）</summary>
    Adjust = 4,
}

/// <summary>入出庫の記録。在庫の正しい値は、この記録の合計。</summary>
public class StockMovement
{
    public long Id { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public MovementType Type { get; set; }

    /// <summary>在庫の増減（入荷は +、出庫・廃棄は −、棚卸調整はどちらも）。</summary>
    public int Delta { get; set; }

    /// <summary>この記録のあとの在庫（画面で「何個になったか」を見せるため）。</summary>
    public int StockAfter { get; set; }

    public DateTime OccurredAt { get; set; }

    /// <summary>担当（記録した人の表示名）。</summary>
    public string Actor { get; set; } = "";

    public string? Note { get; set; }

    /// <summary>発注書の入荷として記録したとき、その発注書。</summary>
    public int? PurchaseOrderId { get; set; }
}
