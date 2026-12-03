namespace InventoryManager.Models;

/// <summary>
/// 発注点アラート。現在庫が発注点を下回ったときに1件作り、発注点以上に戻る（入荷する）まで同じ商品では作らない。
/// </summary>
public class StockAlert
{
    public int Id { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>知らせたときの在庫。</summary>
    public int StockAtAlert { get; set; }

    /// <summary>知らせたときの発注点。</summary>
    public int ReorderPoint { get; set; }

    /// <summary>発注点以上に戻った日時。null ならまだ続いている。</summary>
    public DateTime? ResolvedAt { get; set; }

    public bool IsOpen => ResolvedAt is null;
}
