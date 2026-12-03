using InventoryManager.Models;
using Microsoft.AspNetCore.Components.Authorization;

namespace InventoryManager.Services;

/// <summary>いまログインしている人を Actor（担当名と、管理者かどうか）にする。</summary>
public sealed class CurrentActor(AuthenticationStateProvider auth)
{
    public async Task<Actor> GetAsync()
    {
        var user = (await auth.GetAuthenticationStateAsync()).User;
        var name = user.FindFirst(AppClaimsFactory.DisplayNameClaim)?.Value ?? user.Identity?.Name ?? "不明";
        return new Actor(name, user.IsInRole(Roles.Admin));
    }
}
