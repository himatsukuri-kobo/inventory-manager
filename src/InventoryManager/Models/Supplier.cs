using System.ComponentModel.DataAnnotations;

namespace InventoryManager.Models;

/// <summary>発注のしかた。発注書の出し方と、README の「納品時に足すもの」（自動送信）に関わる。</summary>
public enum OrderMethod
{
    Email = 0,
    Fax = 1,
    Web = 2,
}

/// <summary>仕入先。連絡先はすべて架空。</summary>
public class Supplier
{
    public int Id { get; set; }

    [Required(ErrorMessage = "仕入先の名前を入れてください。"), StringLength(60)]
    public string Name { get; set; } = "";

    /// <summary>担当者の名前など。</summary>
    [StringLength(60)]
    public string? ContactName { get; set; }

    [StringLength(30)]
    public string? Phone { get; set; }

    [StringLength(30)]
    public string? Fax { get; set; }

    [StringLength(100)]
    public string? Email { get; set; }

    [StringLength(200)]
    public string? WebUrl { get; set; }

    public OrderMethod OrderMethod { get; set; }

    /// <summary>発注してから届くまでの日数。</summary>
    [Range(0, 60, ErrorMessage = "リードタイムは0〜60日で入れてください。")]
    public int LeadTimeDays { get; set; } = 2;

    [StringLength(200)]
    public string? Note { get; set; }

    public int SortOrder { get; set; }

    public List<Product> Products { get; set; } = [];
}
