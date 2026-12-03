using InventoryManager.Services;
using Microsoft.AspNetCore.Components;

namespace InventoryManager.Components.Shared;

/// <summary>
/// 在庫が変わったら読み直して描き直す画面の土台。
/// ほかの端末（厨房のタブレットなど）で入出庫を記録すると、開いている画面がその場で変わる。
/// </summary>
public abstract class LiveComponent : ComponentBase, IDisposable
{
    [Inject] protected InventoryEvents Events { get; set; } = default!;

    protected abstract Task LoadAsync();

    /// <summary>この画面が読み直すきっかけ（既定: 在庫・発注・商品の変更）。</summary>
    protected virtual bool ShouldReload(InventoryChange change) => change != InventoryChange.Notified;

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
        Events.Changed += OnChanged;
    }

    private void OnChanged(InventoryChange change)
    {
        if (!ShouldReload(change)) return;
        _ = InvokeAsync(async () =>
        {
            await LoadAsync();
            StateHasChanged();
        });
    }

    public virtual void Dispose()
    {
        Events.Changed -= OnChanged;
        GC.SuppressFinalize(this);
    }
}
