using Microsoft.AspNetCore.Identity;

namespace InventoryManager.Models;

/// <summary>ログインする人。入出庫の「担当」には表示名を残す。</summary>
public class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
}

/// <summary>役割。管理者は全部、スタッフは入出庫の記録だけ。</summary>
public static class Roles
{
    public const string Admin = "Admin";
    public const string Staff = "Staff";

    /// <summary>[Authorize(Roles = ...)] 用: 管理者とスタッフのどちらでも。</summary>
    public const string AdminOrStaff = Admin + "," + Staff;

    public static string Label(string role) => role switch
    {
        Admin => "管理者",
        Staff => "スタッフ",
        _ => role,
    };
}
