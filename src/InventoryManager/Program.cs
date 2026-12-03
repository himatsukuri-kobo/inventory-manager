using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using InventoryManager.Components;
using InventoryManager.Data;
using InventoryManager.Models;
using InventoryManager.Services;
using InventoryManager.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.WebEncoders;

var builder = WebApplication.CreateBuilder(args);

// DB: SQLite（App_Data/inventory.db）。画面ごと・処理ごとに短い DbContext を作る（Blazor Server では長く持たない）
var connectionString = builder.Configuration.GetConnectionString("Default") ?? "Data Source=App_Data/inventory.db";
var dataSource = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource;
if (Path.GetDirectoryName(Path.GetFullPath(dataSource)) is { } dir) Directory.CreateDirectory(dir);
builder.Services.AddDbContextFactory<AppDbContext>(o => o.UseSqlite(connectionString));

// ログイン（ASP.NET Core Identity・クッキー）。役割は「管理者」と「スタッフ」（入出庫の記録だけ）
builder.Services
    .AddIdentity<AppUser, IdentityRole>(o =>
    {
        o.Password.RequiredLength = 8;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        o.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddClaimsPrincipalFactory<AppClaimsFactory>()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.Name = "InventoryManager.Auth";
    o.ExpireTimeSpan = TimeSpan.FromHours(12);
    o.SlidingExpiration = true;
});
builder.Services.AddAuthorization();
builder.Services.AddCascadingAuthenticationState();

// Blazor Web App（Interactive Server）
builder.Services.AddRazorComponents().AddInteractiveServerComponents();

// 日本語を &#x...; にせず、そのまま HTML に出す
builder.Services.Configure<WebEncoderOptions>(o => o.TextEncoderSettings = new TextEncoderSettings(UnicodeRanges.All));

builder.Services.Configure<ShopOptions>(builder.Configuration.GetSection("Shop"));
builder.Services.Configure<NotifyOptions>(builder.Configuration.GetSection("Notify"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => new ShopClock(sp.GetRequiredService<TimeProvider>(), builder.Configuration["Shop:TimeZone"]));
builder.Services.AddSingleton<InventoryEvents>();

// 通知: 画面のお知らせ・メール（送信箱）・Slack・Chatwork。行き先を足すときは INotifier を1つ登録する
builder.Services.AddHttpClient("webhook", c => c.Timeout = TimeSpan.FromSeconds(10));
builder.Services.AddScoped<INotifier, InAppNotifier>();
builder.Services.AddScoped<INotifier, EmailOutboxNotifier>();
builder.Services.AddScoped<INotifier>(sp => new SlackNotifier(sp.GetRequiredService<IHttpClientFactory>().CreateClient("webhook"), sp.GetRequiredService<IOptions<NotifyOptions>>()));
builder.Services.AddScoped<INotifier>(sp => new ChatworkNotifier(sp.GetRequiredService<IHttpClientFactory>().CreateClient("webhook"), sp.GetRequiredService<IOptions<NotifyOptions>>()));
builder.Services.AddScoped<NotificationDispatcher>();

builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<StocktakeService>();
builder.Services.AddScoped<CatalogService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<NotificationQuery>();
builder.Services.AddScoped<CurrentActor>();

var app = builder.Build();

// 初回起動時: マイグレーションを当て、架空のサンプルデータとユーザー（管理者・スタッフ）を作る
using (var scope = app.Services.CreateScope())
{
    await SeedData.InitializeAsync(scope.ServiceProvider, app.Configuration);
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}

var ja = new CultureInfo("ja-JP");
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(ja),
    SupportedCultures = [ja],
    SupportedUICultures = [ja],
});

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.MapPost("/Account/Logout", async (SignInManager<AppUser> signIn) =>
{
    await signIn.SignOutAsync();
    return Results.LocalRedirect("/Account/Login");
});

// 発注リストの CSV（Excel で文字化けしない UTF-8 BOM つき）。supplierId を付けると、その仕入先の分だけ
app.MapGet("/orders/plan.csv", async ([FromQuery] int? supplierId, OrderService orders, ShopClock clock) =>
{
    var groups = (await orders.GetPlanAsync()).Where(g => supplierId is null || g.SupplierId == supplierId).ToList();
    var name = $"order-list-{clock.Now:yyyyMMdd}{(supplierId is null ? "" : "-" + supplierId)}.csv";
    return Results.File(CsvExporter.ToBytes(CsvExporter.OrderList(groups)), "text/csv; charset=utf-8", name);
}).RequireAuthorization(p => p.RequireRole(Roles.Admin));

app.Run();

/// <summary>ログインした人のクッキーに、表示名（入出庫の「担当」に残す名前）を入れる。</summary>
public sealed class AppClaimsFactory(UserManager<AppUser> users, RoleManager<IdentityRole> roles, IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<AppUser, IdentityRole>(users, roles, options)
{
    public const string DisplayNameClaim = "display_name";

    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(AppUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        identity.AddClaim(new Claim(DisplayNameClaim, string.IsNullOrEmpty(user.DisplayName) ? user.UserName ?? "" : user.DisplayName));
        return identity;
    }
}

// WebApplicationFactory などから参照できるようにする
public partial class Program;
