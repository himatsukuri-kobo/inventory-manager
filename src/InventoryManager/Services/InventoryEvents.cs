namespace InventoryManager.Services;

public enum InventoryChange
{
    Stock,
    Order,
    Notified,
    Master,
}

/// <summary>
/// 在庫が変わったことを、開いているほかの画面に知らせる（Blazor Server の画面はサーバーとつながっているので、すぐ描き直せる）。
/// 例: 厨房のタブレットで出庫を記録すると、事務所の PC のダッシュボードと在庫一覧がその場で変わる。
/// 1台のサーバーの中だけで伝わる。サーバーを複数台にするときは Redis などに置き換える。
/// </summary>
public sealed class InventoryEvents
{
    public event Action<InventoryChange>? Changed;

    public void Publish(InventoryChange change)
    {
        var handlers = Changed;
        if (handlers is null) return;
        foreach (var h in handlers.GetInvocationList().Cast<Action<InventoryChange>>())
        {
            try
            {
                h(change);
            }
            catch (ObjectDisposedException)
            {
                // 閉じた画面からの購読が残っていた場合は無視する
            }
        }
    }
}
