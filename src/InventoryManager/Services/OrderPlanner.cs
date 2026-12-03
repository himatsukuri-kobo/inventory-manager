namespace InventoryManager.Services;

/// <summary>発注数の計算に使う、商品1つ分の数字。</summary>
public sealed record PlanItem(
    int ProductId,
    string Name,
    string Category,
    string Unit,
    int SupplierId,
    string SupplierName,
    int SupplierSortOrder,
    int Stock,
    int ReorderPoint,
    int TargetStock,
    int OrderLot,
    int OnOrder,
    int UnitPrice,
    bool IsActive = true);

/// <summary>発注の提案（1行）。</summary>
public sealed record OrderSuggestion(PlanItem Item, int Quantity)
{
    public int Amount => Quantity * Item.UnitPrice;
}

/// <summary>仕入先ごとにまとめた発注の提案。</summary>
public sealed record SupplierGroup(int SupplierId, string SupplierName, IReadOnlyList<OrderSuggestion> Lines)
{
    public int Total => Lines.Sum(l => l.Amount);
}

/// <summary>
/// 発注リストの計算（DB を使わない）。
/// 発注数 = 適正在庫 − 現在庫 − 発注中（届いていない数）。1回の発注単位（ロット）の倍数に切り上げる。
/// 発注リストに載せるのは「現在庫 ＋ 発注中」が発注点を下回るもの（もう発注してあるものを二重に頼まないため）。
/// </summary>
public static class OrderPlanner
{
    public static int SuggestQuantity(int stock, int onOrder, int targetStock, int lot)
    {
        if (lot <= 0) lot = 1;
        var need = targetStock - stock - onOrder;
        if (need <= 0) return 0;
        return (need + lot - 1) / lot * lot;
    }

    public static bool NeedsOrder(PlanItem item) =>
        item.IsActive && item.Stock + item.OnOrder < item.ReorderPoint;

    public static OrderSuggestion? Suggest(PlanItem item)
    {
        if (!NeedsOrder(item)) return null;
        var qty = SuggestQuantity(item.Stock, item.OnOrder, item.TargetStock, item.OrderLot);
        return qty > 0 ? new OrderSuggestion(item, qty) : null;
    }

    /// <summary>発注が必要なものを、仕入先ごとにまとめる（仕入先の並び順 → カテゴリ → 商品名）。</summary>
    public static IReadOnlyList<SupplierGroup> GroupBySupplier(IEnumerable<PlanItem> items) =>
        items
            .Select(Suggest)
            .OfType<OrderSuggestion>()
            .GroupBy(s => new { s.Item.SupplierId, s.Item.SupplierName, s.Item.SupplierSortOrder })
            .OrderBy(g => g.Key.SupplierSortOrder).ThenBy(g => g.Key.SupplierName, StringComparer.Ordinal)
            .Select(g => new SupplierGroup(
                g.Key.SupplierId,
                g.Key.SupplierName,
                g.OrderBy(s => s.Item.Category, StringComparer.Ordinal).ThenBy(s => s.Item.Name, StringComparer.Ordinal).ToList()))
            .ToList();

    /// <summary>画面で数を直したときも、ロットの倍数にそろえる（0 以下は 0）。</summary>
    public static int RoundUpToLot(int quantity, int lot)
    {
        if (quantity <= 0) return 0;
        if (lot <= 0) lot = 1;
        return (quantity + lot - 1) / lot * lot;
    }
}
