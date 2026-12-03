using System.Text.Json;
using InventoryManager.Models;
using InventoryManager.Services;
using InventoryManager.Services.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace InventoryManager.Tests;

public class AlertTests : IDisposable
{
    private readonly TestDb _db = new();
    private readonly int _supplier;

    public AlertTests() => _supplier = _db.AddSupplier("みどり乳業");

    public void Dispose() => _db.Dispose();

    private async Task<int> OpenAlerts(int productId)
    {
        await using var ctx = _db.CreateDbContext();
        return await ctx.StockAlerts.CountAsync(a => a.ProductId == productId && a.ResolvedAt == null);
    }

    private async Task<int> AllAlerts(int productId)
    {
        await using var ctx = _db.CreateDbContext();
        return await ctx.StockAlerts.CountAsync(a => a.ProductId == productId);
    }

    private async Task<List<Notification>> NotificationsAsync()
    {
        await using var ctx = _db.CreateDbContext();
        return await ctx.Notifications.OrderBy(n => n.Id).ToListAsync();
    }

    [Theory]
    [InlineData(true, 2, 3, false, AlertAction.Create)]
    [InlineData(true, 3, 3, false, AlertAction.None)]     // 発注点ちょうどはまだ
    [InlineData(true, 1, 3, true, AlertAction.None)]      // 続いている間は出さない
    [InlineData(true, 3, 3, true, AlertAction.Resolve)]   // 発注点まで戻ったら閉じる
    [InlineData(false, 0, 3, false, AlertAction.None)]    // 使っていない商品
    [InlineData(false, 0, 3, true, AlertAction.Resolve)]
    public void アラートの決まり(bool active, int stock, int reorderPoint, bool hasOpen, AlertAction expected)
    {
        Assert.Equal(expected, AlertRule.Decide(active, stock, reorderPoint, hasOpen));
    }

    [Fact]
    public async Task 発注点を下回るとアラートが1件でき4つの行き先に出る()
    {
        var id = _db.AddProduct("牛乳 1L", _supplier, stock: 13, reorderPoint: 12, target: 30, lot: 6);

        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 2), TestDb.Staff);

        Assert.NotNull(r.AlertCreated);
        Assert.Equal(1, await OpenAlerts(id));
        var sent = await NotificationsAsync();
        Assert.Equal(
            [NotificationChannel.InApp, NotificationChannel.Email, NotificationChannel.Slack, NotificationChannel.Chatwork],
            sent.Select(n => n.Channel).ToArray());
        Assert.All(sent, n => Assert.Contains("牛乳 1L", n.Title));
        // 発注の目安: 30 − 11 = 19 → 6 の倍数に切り上げて 24
        Assert.Contains("発注の目安: 24 個", sent[0].Body);
        Assert.Equal(NotificationStatus.Outbox, sent[1].Status);
        Assert.Equal("owner@example.com", sent[1].Recipient);
        Assert.Equal(NotificationStatus.Mock, sent[2].Status);
        Assert.Equal(NotificationStatus.Mock, sent[3].Status);
    }

    [Fact]
    public async Task 発注点ちょうどでは知らせない()
    {
        var id = _db.AddProduct("卵", _supplier, stock: 5, reorderPoint: 3);
        var r = await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 2), TestDb.Staff);
        Assert.Null(r.AlertCreated);
        Assert.Empty(await NotificationsAsync());
    }

    [Fact]
    public async Task 下回ったまま出庫を続けても入荷するまで2回目は出ない()
    {
        var id = _db.AddProduct("生クリーム", _supplier, stock: 6, reorderPoint: 5);
        var inv = _db.Inventory;

        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 2), TestDb.Staff); // 4 → 知らせる
        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 1), TestDb.Staff); // 3
        await inv.RecordAsync(new RecordRequest(id, MovementType.Waste, 1), TestDb.Staff); // 2
        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 2), TestDb.Staff); // 0

        Assert.Equal(1, await AllAlerts(id));
        Assert.Equal(4, (await NotificationsAsync()).Count);
    }

    [Fact]
    public async Task 入荷で発注点以上に戻るとアラートが閉じ_また下回ると新しく出る()
    {
        var id = _db.AddProduct("バター", _supplier, stock: 4, reorderPoint: 3, target: 8);
        var inv = _db.Inventory;

        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 2), TestDb.Staff); // 2 → 1件目
        await inv.RecordAsync(new RecordRequest(id, MovementType.Receive, 6), TestDb.Staff); // 8 → 閉じる
        Assert.Equal(0, await OpenAlerts(id));

        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 6), TestDb.Staff); // 2 → 2件目
        Assert.Equal(1, await OpenAlerts(id));
        Assert.Equal(2, await AllAlerts(id));
        Assert.Equal(8, (await NotificationsAsync()).Count);
    }

    [Fact]
    public async Task 入荷しても発注点未満のままならアラートは続く()
    {
        var id = _db.AddProduct("チーズ", _supplier, stock: 3, reorderPoint: 5, target: 8);
        var inv = _db.Inventory;
        await inv.RecordAsync(new RecordRequest(id, MovementType.Use, 1), TestDb.Staff); // 2 → 出る
        await inv.RecordAsync(new RecordRequest(id, MovementType.Receive, 1), TestDb.Staff); // 3（まだ下）
        Assert.Equal(1, await OpenAlerts(id));
    }

    [Fact]
    public async Task 発注点を上げるとその場でアラートが出る()
    {
        var id = _db.AddProduct("オーツミルク", _supplier, stock: 4, reorderPoint: 2, target: 10);
        var catalog = _db.Catalog;
        var p = (await catalog.GetProductAsync(id))!;
        p.ReorderPoint = 6;

        var r = await catalog.SaveProductAsync(p, TestDb.Admin);

        Assert.True(r.Ok, r.Error);
        Assert.Equal(1, await OpenAlerts(id));
    }

    [Fact]
    public async Task メールを止めているとメールは出さない()
    {
        _db.Notify.EmailEnabled = false;
        var id = _db.AddProduct("パン", _supplier, stock: 4, reorderPoint: 4);
        await _db.Inventory.RecordAsync(new RecordRequest(id, MovementType.Use, 1), TestDb.Staff);
        Assert.DoesNotContain(await NotificationsAsync(), n => n.Channel == NotificationChannel.Email);
    }

    private static AlertMessage Sample() => new(1, 1, "ブレンド豆「こもれび」", "コーヒー豆", "袋", 2, 4, 8, "まめのき珈琲", TestDb.Now, "テストカフェ");

    [Fact]
    public async Task Slackの送る中身はJSONで商品名と数が入る()
    {
        var n = await new SlackNotifier(new HttpClient(new NoNetworkHandler()), Options.Create(new NotifyOptions())).SendAsync(Sample());

        Assert.Equal(NotificationStatus.Mock, n.Status);
        using var doc = JsonDocument.Parse(n.Payload!);
        Assert.Equal("【要発注】ブレンド豆「こもれび」（残り 2 袋）", doc.RootElement.GetProperty("text").GetString());
        Assert.Contains("発注の目安", n.Payload);
        Assert.Contains("まめのき珈琲", n.Payload);
    }

    [Fact]
    public async Task ChatworkはURLエンコードしたbodyで送る()
    {
        var n = await new ChatworkNotifier(new HttpClient(new NoNetworkHandler()), Options.Create(new NotifyOptions())).SendAsync(Sample());

        Assert.Equal(NotificationStatus.Mock, n.Status);
        Assert.StartsWith("body=", n.Payload);
        var body = Uri.UnescapeDataString(n.Payload!["body=".Length..]);
        Assert.StartsWith("[info][title]【要発注】", body);
        Assert.EndsWith("[/info]", body);
    }

    [Fact]
    public async Task URLを設定するとSlackに実際に送る()
    {
        var handler = new RecordingHandler();
        var options = Options.Create(new NotifyOptions { SlackWebhookUrl = "https://hooks.slack.example/services/T000/B000/XXXX" });

        var n = await new SlackNotifier(new HttpClient(handler), options).SendAsync(Sample());

        Assert.Equal(NotificationStatus.Sent, n.Status);
        var (req, body) = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("hooks.slack.example", req.RequestUri!.Host);
        Assert.Equal(n.Payload, body);
    }

    [Fact]
    public async Task 送れなかったときは失敗として残しほかの行き先は止めない()
    {
        var handler = new RecordingHandler(System.Net.HttpStatusCode.InternalServerError);
        var options = Options.Create(new NotifyOptions { SlackWebhookUrl = "https://hooks.slack.example/x" });
        var notifiers = new List<INotifier>
        {
            new InAppNotifier(options),
            new SlackNotifier(new HttpClient(handler), options),
            new ThrowingNotifier(),
            new EmailOutboxNotifier(options),
        };
        var dispatcher = new NotificationDispatcher(notifiers, _db, _db.Clock, _db.Events, NullLogger<NotificationDispatcher>.Instance);

        var results = await dispatcher.DispatchAsync(Sample());

        Assert.Equal(4, results.Count);
        Assert.Equal(NotificationStatus.Failed, results[1].Status);
        Assert.Equal("HTTP 500", results[1].Error);
        Assert.Equal(NotificationStatus.Failed, results[2].Status);
        Assert.Equal(NotificationStatus.Outbox, results[3].Status);
        Assert.Equal(4, (await NotificationsAsync()).Count);
    }

    private sealed class ThrowingNotifier : INotifier
    {
        public NotificationChannel Channel => NotificationChannel.Chatwork;
        public bool Enabled => true;
        public Task<Notification> SendAsync(AlertMessage message, CancellationToken ct = default) => throw new InvalidOperationException("つながりません");
    }
}
