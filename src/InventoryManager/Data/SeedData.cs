using System.Globalization;
using InventoryManager.Models;
using InventoryManager.Services;
using InventoryManager.Services.Notifications;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data;

/// <summary>
/// 初回起動時のサンプルデータ（すべて架空）。
/// 「カフェ こもれび」の材料・消耗品・物販 33 品目と仕入先 4 社、直近 30 日の入出庫を作る。
/// 30 日分の入出庫は、毎日の使用量と「発注点を下回ったら発注 → リードタイム後に入荷」を順に計算して作るので、
/// 在庫の数字・発注書・アラートのつじつまが合っている。直近数日は発注していない品目があるので、要発注が何件か出る。
/// </summary>
public static class SeedData
{
    public const int Days = 30;

    public static async Task InitializeAsync(IServiceProvider services, IConfiguration config)
    {
        var dbFactory = services.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            await db.Database.MigrateAsync();
            // 同時書き込みに強くする（読み取りが書き込みを待たない）
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        }

        await EnsureUsersAsync(services, config);

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            if (await db.Products.AnyAsync()) return;
        }

        var clock = services.GetRequiredService<ShopClock>();
        List<int> alertsToNotify;
        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            alertsToNotify = await SeedInventoryAsync(db, clock.Now);
        }

        // 直近のアラートは、実際の通知の仕組み（画面・メール送信箱・Slack/Chatwork のモック）を通して記録する
        var inventory = services.GetRequiredService<InventoryService>();
        foreach (var id in alertsToNotify)
        {
            await inventory.NotifyAlertAsync(id);
        }

        await using (var db = await dbFactory.CreateDbContextAsync())
        {
            // 前の日までのお知らせは「読んだ」ことにする（今日の分だけ未読で残す）
            var today = clock.Today.ToDateTime(TimeOnly.MinValue);
            await db.Notifications.Where(n => n.CreatedAt < today).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
        }
    }

    private static async Task EnsureUsersAsync(IServiceProvider services, IConfiguration config)
    {
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { Roles.Admin, Roles.Staff })
        {
            if (!await roles.RoleExistsAsync(role)) await roles.CreateAsync(new IdentityRole(role));
        }

        var users = services.GetRequiredService<UserManager<AppUser>>();
        await EnsureUserAsync(users, config["Admin:Email"] ?? "admin@example.com", config["Admin:Password"] ?? "Demo-2026!", "森（店長）", Roles.Admin);
        await EnsureUserAsync(users, config["Staff:Email"] ?? "staff@example.com", config["Staff:Password"] ?? "Demo-2026!", "佐藤（スタッフ）", Roles.Staff);
    }

    private static async Task EnsureUserAsync(UserManager<AppUser> users, string email, string password, string displayName, string role)
    {
        if (await users.FindByEmailAsync(email) is not null) return;
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true, DisplayName = displayName };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("ユーザーを作れませんでした: " + string.Join(" / ", result.Errors.Select(e => e.Description)));
        }

        await users.AddToRoleAsync(user, role);
    }

    private sealed record Item(string Name, string Category, string Unit, int Supplier, int ReorderPoint, int Target, int Lot, int Price, double DailyUse, bool Sold = false, bool Perishable = false, bool HoldOrder = false);

    /// <summary>仕入先（すべて架空。電話番号は 0000 を含む使われない番号、メールは example.com）。</summary>
    internal static List<Supplier> Suppliers() =>
    [
        new() { Name = "まめのき珈琲ロースター", ContactName = "営業部 木村", Phone = "03-0000-1101", Email = "order@mamenoki.example.com", WebUrl = "https://mamenoki.example.com/order", OrderMethod = OrderMethod.Web, LeadTimeDays = 3, SortOrder = 1, Note = "焙煎日に合わせて発送。15時までの注文は翌々日に焙煎" },
        new() { Name = "みどり乳業 販売店", ContactName = "配送係 中村", Phone = "03-0000-2202", Fax = "03-0000-2203", OrderMethod = OrderMethod.Fax, LeadTimeDays = 1, SortOrder = 2, Note = "FAX は前日17時まで。日曜は配送なし" },
        new() { Name = "さくら食品卸", ContactName = "担当 山本", Phone = "03-0000-3303", Email = "juchu@sakura-foods.example.com", OrderMethod = OrderMethod.Email, LeadTimeDays = 2, SortOrder = 3 },
        new() { Name = "ひかり包材", ContactName = "カスタマー窓口", Phone = "03-0000-4404", WebUrl = "https://hikari-hozai.example.com", OrderMethod = OrderMethod.Web, LeadTimeDays = 4, SortOrder = 4, Note = "5,000円以上で送料無料" },
    ];

    // 仕入先: 1=珈琲 2=乳業 3=食品卸 4=包材。HoldOrder=true は「直近で発注を忘れている」想定（要発注に出る）
    private static readonly Item[] Items =
    [
        new("ブレンド豆「こもれび」", "コーヒー豆・茶葉", "袋(1kg)", 1, 4, 10, 2, 3200, 0.9, HoldOrder: true),
        new("深煎りマンデリン", "コーヒー豆・茶葉", "袋(500g)", 1, 3, 8, 2, 2600, 0.5),
        new("エチオピア イルガチェフェ", "コーヒー豆・茶葉", "袋(500g)", 1, 2, 6, 1, 2900, 0.3),
        new("デカフェ コロンビア", "コーヒー豆・茶葉", "袋(500g)", 1, 2, 4, 1, 2800, 0.15, HoldOrder: true),
        new("水出しコーヒーパック", "コーヒー豆・茶葉", "箱(20袋)", 1, 3, 8, 2, 1800, 0.35),
        new("アールグレイ茶葉", "コーヒー豆・茶葉", "袋(250g)", 1, 2, 5, 1, 1500, 0.2),
        new("ほうじ茶", "コーヒー豆・茶葉", "袋(200g)", 1, 2, 5, 1, 900, 0.2),
        new("ルイボスティー", "コーヒー豆・茶葉", "箱(50袋)", 1, 1, 3, 1, 1400, 0.1),
        new("牛乳 1L", "乳製品・卵", "本", 2, 12, 30, 6, 230, 6, Perishable: true),
        new("生クリーム 35%", "乳製品・卵", "本(200ml)", 2, 6, 16, 4, 420, 2, Perishable: true),
        new("オーツミルク", "乳製品・卵", "本(1L)", 2, 4, 12, 6, 380, 1.2, HoldOrder: true),
        new("無塩バター", "乳製品・卵", "個(450g)", 2, 3, 8, 2, 1150, 0.6),
        new("クリームチーズ", "乳製品・卵", "個(1kg)", 2, 2, 5, 1, 1980, 0.3),
        new("卵 Mサイズ", "乳製品・卵", "パック(10個)", 2, 6, 15, 5, 320, 2, Perishable: true),
        new("強力粉", "製菓・食材", "袋(2.5kg)", 3, 2, 6, 2, 1100, 0.35),
        new("薄力粉", "製菓・食材", "袋(1kg)", 3, 3, 8, 2, 420, 0.6, HoldOrder: true),
        new("グラニュー糖", "製菓・食材", "袋(1kg)", 3, 3, 8, 2, 380, 0.5),
        new("きび砂糖", "製菓・食材", "袋(1kg)", 3, 2, 5, 1, 450, 0.25),
        new("製菓用チョコレート", "製菓・食材", "袋(1kg)", 3, 2, 5, 1, 2400, 0.3, HoldOrder: true),
        new("バニラビーンズ", "製菓・食材", "本", 3, 4, 10, 5, 350, 0.4),
        new("ガムシロップ", "製菓・食材", "本(1L)", 3, 2, 6, 2, 600, 0.35),
        new("メープルシロップ", "製菓・食材", "本(500g)", 3, 2, 5, 1, 1600, 0.2),
        new("冷凍ブルーベリー", "製菓・食材", "袋(500g)", 3, 3, 8, 2, 780, 0.5),
        new("天然酵母の食パン", "製菓・食材", "斤", 3, 4, 10, 2, 380, 2.5, Perishable: true),
        new("オーツ麦（グラノーラ用）", "製菓・食材", "袋(1kg)", 3, 2, 5, 1, 680, 0.3),
        new("テイクアウトカップ 12oz", "消耗品", "束(50個)", 4, 4, 10, 2, 1250, 0.7, HoldOrder: true),
        new("カップ用フタ 12oz", "消耗品", "束(50個)", 4, 4, 10, 2, 800, 0.7),
        new("紙ストロー", "消耗品", "箱(250本)", 4, 2, 5, 1, 1300, 0.2),
        new("紙ナプキン", "消耗品", "束(100枚)", 4, 6, 16, 4, 180, 1.5),
        new("テイクアウト用紙袋", "消耗品", "束(50枚)", 4, 3, 8, 2, 950, 0.3),
        new("コーヒーフィルター", "消耗品", "箱(100枚)", 4, 2, 6, 2, 520, 0.3),
        new("ドリップバッグ 5個入り", "物販", "個", 1, 6, 15, 5, 600, 0.8, Sold: true),
        new("オリジナルマグカップ", "物販", "個", 4, 2, 6, 2, 1200, 0.15, Sold: true),
    ];

    private static readonly string[] Actors = ["森（店長）", "佐藤（スタッフ）", "高橋（スタッフ）"];

    /// <summary>入出庫を 30 日分つくって保存する。通知すべき（直近の）アラートの Id を返す。</summary>
    internal static async Task<List<int>> SeedInventoryAsync(AppDbContext db, DateTime now)
    {
        var rng = new Random(20261203);
        var today = DateOnly.FromDateTime(now);
        var start = today.AddDays(-Days);

        var suppliers = Suppliers();
        db.Suppliers.AddRange(suppliers);
        var products = Items.Select((it, i) => new Product
        {
            Name = it.Name,
            Category = it.Category,
            Unit = it.Unit,
            Supplier = suppliers[it.Supplier - 1],
            ReorderPoint = it.ReorderPoint,
            TargetStock = it.Target,
            OrderLot = it.Lot,
            UnitPrice = it.Price,
            SortOrder = i + 1,
        }).ToList();
        db.Products.AddRange(products);
        await db.SaveChangesAsync();

        var movements = new List<StockMovement>();
        var orders = new List<PurchaseOrder>();
        var alerts = new List<StockAlert>();
        var openAlert = new Dictionary<int, StockAlert>();
        // 届く予定: (届く日, 発注書の行)
        var pending = new List<(DateOnly Arrive, PurchaseOrderLine Line, PurchaseOrder Order)>();

        void Add(Product p, MovementType type, int delta, DateTime at, string actor, string? note = null)
        {
            p.Stock += delta;
            movements.Add(new StockMovement { ProductId = p.Id, Product = p, Type = type, Delta = delta, StockAfter = p.Stock, OccurredAt = at, Actor = actor, Note = note });
            var hasOpen = openAlert.TryGetValue(p.Id, out var open);
            switch (AlertRule.Decide(true, p.Stock, p.ReorderPoint, hasOpen))
            {
                case AlertAction.Create:
                    var a = new StockAlert { ProductId = p.Id, Product = p, CreatedAt = at, StockAtAlert = p.Stock, ReorderPoint = p.ReorderPoint };
                    alerts.Add(a);
                    openAlert[p.Id] = a;
                    break;
                case AlertAction.Resolve:
                    open!.ResolvedAt = at;
                    openAlert.Remove(p.Id);
                    break;
            }
        }

        // 30 日前: 開始時の棚卸（在庫を適正在庫の 6〜9 割から始める）
        var openingAt = start.ToDateTime(new TimeOnly(8, 30));
        foreach (var p in products)
        {
            var opening = Math.Max(p.ReorderPoint + 1, (int)Math.Round(p.TargetStock * (0.6 + rng.NextDouble() * 0.3)));
            Add(p, MovementType.Adjust, opening, openingAt, Actors[0], "開始時の棚卸");
        }

        var orderSeq = new Dictionary<DateOnly, int>();
        var receiptLinks = new List<(StockMovement Movement, PurchaseOrder Order)>();
        for (var day = start.AddDays(1); day <= today; day = day.AddDays(1))
        {
            var isToday = day == today;
            // その日の出来事を集めて、時刻順に当てる（記録ごとの「記録後の在庫」が時刻の順に合うように）
            var events = new List<(DateTime At, Action Apply)>();

            // 午前: 届く予定の入荷（今日の分で、まだ時刻が来ていないものは発注中のまま残る）
            {
                foreach (var arrival in pending.Where(x => x.Arrive == day).ToList())
                {
                    var at = day.ToDateTime(new TimeOnly(10, 0)).AddMinutes(rng.Next(0, 40));
                    var actor = Actors[rng.Next(Actors.Length)];
                    events.Add((at, () =>
                    {
                        pending.Remove(arrival);
                        var p = products.First(x => x.Id == arrival.Line.ProductId);
                        Add(p, MovementType.Receive, arrival.Line.Quantity, at, actor, $"{arrival.Order.Number} の入荷");
                        receiptLinks.Add((movements[^1], arrival.Order));
                        arrival.Line.ReceivedQuantity = arrival.Line.Quantity;
                        if (arrival.Order.Lines.All(l => l.ReceivedQuantity >= l.Quantity))
                        {
                            arrival.Order.Status = PurchaseOrderStatus.Received;
                            arrival.Order.ReceivedAt = at;
                        }
                    }));
                }
            }

            // 営業中: 使用・販売（1日の量をいくつかに分けて記録）
            var weekend = day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
            foreach (var (p, item) in products.Zip(Items))
            {
                var rate = item.DailyUse * (weekend ? 1.4 : 1.0);
                var qty = (int)Math.Floor(rate) + (rng.NextDouble() < rate - Math.Floor(rate) ? 1 : 0);
                while (qty > 0)
                {
                    var chunk = Math.Min(qty, 1 + rng.Next(0, Math.Max(1, (int)Math.Ceiling(rate / 2))));
                    qty -= chunk;
                    var at = day.ToDateTime(new TimeOnly(9, 0)).AddMinutes(rng.Next(0, 9 * 60));
                    var actor = Actors[1 + rng.Next(2)];
                    var type = item.Sold ? MovementType.Sale : MovementType.Use;
                    events.Add((at, () =>
                    {
                        if (p.Stock - chunk >= 0) Add(p, type, -chunk, at, actor); // 在庫がないときは使えない（品切れ）
                    }));
                }

                // 生ものはときどき廃棄
                if (item.Perishable && rng.NextDouble() < 0.12)
                {
                    var at = day.ToDateTime(new TimeOnly(19, 30));
                    events.Add((at, () => { if (p.Stock > 1) Add(p, MovementType.Waste, -1, at, Actors[0], "賞味期限切れ"); }));
                }
            }

            // 15 日前: 月なかの棚卸で少しずれを直す
            if (day == today.AddDays(-15))
            {
                var at = day.ToDateTime(new TimeOnly(20, 0));
                foreach (var p in products.Where((_, i) => i % 7 == 3))
                {
                    events.Add((at, () => Add(p, MovementType.Adjust, p.Stock > 1 ? -1 : 1, at, Actors[0], "棚卸（数え直し）")));
                }
            }

            foreach (var e in events.Where(e => !isToday || e.At <= now).OrderBy(e => e.At))
            {
                e.Apply();
            }

            if (isToday) break;

            // 閉店後: 「在庫 ＋ 発注中」が発注点を下回ったものを発注（仕入先ごとに1枚の発注書）
            var daysLeft = today.DayNumber - day.DayNumber;
            var toOrder = products.Zip(Items)
                .Where(x => x.First.Stock + pending.Where(pe => pe.Line.ProductId == x.First.Id).Sum(pe => pe.Line.Remaining) < x.First.ReorderPoint)
                // 直近 6 日は「発注し忘れ」の品目を残す（要発注に出る）
                .Where(x => !(x.Second.HoldOrder && daysLeft <= 6))
                .Select(x => x.First)
                .GroupBy(p => p.Supplier!);
            foreach (var g in toOrder)
            {
                var seq = orderSeq.GetValueOrDefault(day) + 1;
                orderSeq[day] = seq;
                var at = day.ToDateTime(new TimeOnly(18, 30)).AddMinutes(rng.Next(0, 30));
                var order = new PurchaseOrder
                {
                    Number = $"PO-{day.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}-{seq:00}",
                    Supplier = g.Key,
                    Status = PurchaseOrderStatus.Ordered,
                    OrderedAt = at,
                    ExpectedOn = day.AddDays(Math.Max(1, g.Key.LeadTimeDays)),
                    OrderedBy = Actors[0],
                };
                foreach (var p in g)
                {
                    var onOrder = pending.Where(pe => pe.Line.ProductId == p.Id).Sum(pe => pe.Line.Remaining);
                    var qty = OrderPlanner.SuggestQuantity(p.Stock, onOrder, p.TargetStock, p.OrderLot);
                    if (qty <= 0) continue;
                    var line = new PurchaseOrderLine { ProductId = p.Id, Product = p, Quantity = qty, UnitPrice = p.UnitPrice };
                    order.Lines.Add(line);
                    // 入荷はリードタイム後（今日以降なら、発注中のまま残る）
                    pending.Add((order.ExpectedOn, line, order));
                }

                if (order.Lines.Count > 0) orders.Add(order);
            }
        }

        // 「発注し忘れ」の品目は、起動した時刻によらず発注点を下回った状態にする（今朝の仕込みでまとめて使った想定）
        var morning = today.ToDateTime(new TimeOnly(8, 45));
        var prepAt = now > morning ? morning : now.AddMinutes(-5);
        foreach (var (p, item) in products.Zip(Items).Where(x => x.Second.HoldOrder && x.First.Stock >= x.First.ReorderPoint))
        {
            var use = p.Stock - (p.ReorderPoint - 1);
            Add(p, item.Sold ? MovementType.Sale : MovementType.Use, -use, prepAt, Actors[1], "仕込みでまとめて使用");
        }

        db.PurchaseOrders.AddRange(orders);
        db.StockAlerts.AddRange(alerts);
        await db.SaveChangesAsync();
        foreach (var (m, o) in receiptLinks) m.PurchaseOrderId = o.Id;
        db.StockMovements.AddRange(movements);
        await db.SaveChangesAsync();

        // 直近 7 日に出たアラートだけ、通知の記録を作る
        var recent = today.AddDays(-7).ToDateTime(TimeOnly.MinValue);
        return alerts.Where(a => a.CreatedAt >= recent).OrderBy(a => a.CreatedAt).Select(a => a.Id).ToList();
    }
}
