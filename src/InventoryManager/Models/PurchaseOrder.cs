namespace InventoryManager.Models;

public enum PurchaseOrderStatus
{
    /// <summary>発注済み（届くのを待っている）</summary>
    Ordered = 0,

    /// <summary>入荷済み（全部届いた）</summary>
    Received = 1,

    /// <summary>取り消し</summary>
    Cancelled = 2,
}

/// <summary>発注書（仕入先ごと）。発注済みの間、各行の残りの数は「発注中」として発注数の計算から引く。</summary>
public class PurchaseOrder
{
    public int Id { get; set; }

    /// <summary>発注番号（PO-20261203-01 など）。</summary>
    public string Number { get; set; } = "";

    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    public PurchaseOrderStatus Status { get; set; }

    public DateTime OrderedAt { get; set; }

    /// <summary>届く予定の日（発注日 ＋ リードタイム）。</summary>
    public DateOnly ExpectedOn { get; set; }

    public DateTime? ReceivedAt { get; set; }

    public string OrderedBy { get; set; } = "";

    public string? Note { get; set; }

    public List<PurchaseOrderLine> Lines { get; set; } = [];

    public int Total => Lines.Sum(l => l.Quantity * l.UnitPrice);
}

public class PurchaseOrderLine
{
    public int Id { get; set; }

    public int PurchaseOrderId { get; set; }
    public PurchaseOrder? PurchaseOrder { get; set; }

    public int ProductId { get; set; }
    public Product? Product { get; set; }

    public int Quantity { get; set; }

    /// <summary>入荷した数。Quantity に届いたら、この行は済み。</summary>
    public int ReceivedQuantity { get; set; }

    /// <summary>発注したときの単価。</summary>
    public int UnitPrice { get; set; }

    public int Remaining => Math.Max(0, Quantity - ReceivedQuantity);
}
