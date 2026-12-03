using System.ComponentModel.DataAnnotations;

namespace InventoryManager.Models;

/// <summary>
/// 商品（材料・消耗品も含む）。
/// 現在庫（Stock）は入出庫の合計を、入出庫を記録するのと同じトランザクションで更新して持っておく（毎回合計しなくてよいように）。
/// </summary>
public class Product
{
    public int Id { get; set; }

    [Required(ErrorMessage = "商品名を入れてください。"), StringLength(60)]
    public string Name { get; set; } = "";

    [Required(ErrorMessage = "カテゴリを入れてください。"), StringLength(30)]
    public string Category { get; set; } = "";

    /// <summary>数える単位（袋・本・個・箱 など）。</summary>
    [Required(ErrorMessage = "単位を入れてください。"), StringLength(20)]
    public string Unit { get; set; } = "個";

    public int SupplierId { get; set; }
    public Supplier? Supplier { get; set; }

    /// <summary>発注点。現在庫がこれを下回ったら知らせる。</summary>
    [Range(0, 100000, ErrorMessage = "発注点は0以上で入れてください。")]
    public int ReorderPoint { get; set; }

    /// <summary>適正在庫。発注するときは、ここまで戻す数を目安にする。</summary>
    [Range(1, 100000, ErrorMessage = "適正在庫は1以上で入れてください。")]
    public int TargetStock { get; set; }

    /// <summary>1回の発注単位（ロット）。発注数はこの倍数に切り上げる。</summary>
    [Range(1, 10000, ErrorMessage = "発注単位は1以上で入れてください。")]
    public int OrderLot { get; set; } = 1;

    /// <summary>仕入れ単価（税抜・円）。</summary>
    [Range(0, 10000000, ErrorMessage = "単価は0以上で入れてください。")]
    public int UnitPrice { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>現在庫（入出庫の合計。入出庫と同じトランザクションで更新する）。</summary>
    public int Stock { get; set; }

    public int SortOrder { get; set; }

    public bool IsBelowReorderPoint => IsActive && Stock < ReorderPoint;
}
