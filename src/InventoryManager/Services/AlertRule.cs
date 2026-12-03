namespace InventoryManager.Services;

public enum AlertAction
{
    None,

    /// <summary>新しくアラートを出す（通知する）</summary>
    Create,

    /// <summary>続いているアラートを閉じる（発注点以上に戻った）</summary>
    Resolve,
}

/// <summary>
/// 発注点アラートの決まり（DB を使わない）。
/// ・現在庫が発注点を「下回ったら」知らせる（発注点ちょうどは、まだ知らせない）
/// ・同じ商品では、発注点以上に戻る（入荷する）まで2回目を出さない（出庫のたびに通知が鳴らないように）
/// ・使っていない商品（無効）は知らせない
/// </summary>
public static class AlertRule
{
    public static bool IsBelow(bool isActive, int stock, int reorderPoint) => isActive && stock < reorderPoint;

    public static AlertAction Decide(bool isActive, int stock, int reorderPoint, bool hasOpenAlert)
    {
        var below = IsBelow(isActive, stock, reorderPoint);
        if (below && !hasOpenAlert) return AlertAction.Create;
        if (!below && hasOpenAlert) return AlertAction.Resolve;
        return AlertAction.None;
    }
}
