using System.Net.Http.Headers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using InventoryManager.Models;
using Microsoft.Extensions.Options;

namespace InventoryManager.Services.Notifications;

/// <summary>
/// 通知の行き先1つ分。行き先を足すとき（LINE など）は、これを1つ実装して登録するだけでよい。
/// 戻り値の Notification は、送った（記録した）中身として DB に残す。
/// </summary>
public interface INotifier
{
    NotificationChannel Channel { get; }

    bool Enabled { get; }

    Task<Notification> SendAsync(AlertMessage message, CancellationToken ct = default);
}

/// <summary>画面のお知らせ（いつも出す）。ヘッダーのベルと「通知」画面に出る。</summary>
public sealed class InAppNotifier(IOptions<NotifyOptions> options) : INotifier
{
    public NotificationChannel Channel => NotificationChannel.InApp;
    public bool Enabled => true;

    public Task<Notification> SendAsync(AlertMessage message, CancellationToken ct = default) =>
        Task.FromResult(new Notification
        {
            Channel = Channel,
            Status = NotificationStatus.Shown,
            Title = message.Title,
            Body = message.Text(options.Value.PublicBaseUrl),
            Recipient = "画面",
        });
}

/// <summary>メール。このデモでは送らずに送信箱（DB）に残す。本番では SMTP などに差し替える。</summary>
public sealed class EmailOutboxNotifier(IOptions<NotifyOptions> options) : INotifier
{
    public NotificationChannel Channel => NotificationChannel.Email;
    public bool Enabled => options.Value.EmailEnabled && !string.IsNullOrWhiteSpace(options.Value.EmailTo);

    public Task<Notification> SendAsync(AlertMessage message, CancellationToken ct = default) =>
        Task.FromResult(new Notification
        {
            Channel = Channel,
            Status = NotificationStatus.Outbox,
            Title = $"[{message.ShopName}] {message.Title}",
            Body = message.Text(options.Value.PublicBaseUrl) + $"\n\n――\n{message.ShopName} 在庫管理（自動送信）",
            Recipient = options.Value.EmailTo,
        });
}

/// <summary>Webhook 系の共通部分: URL がなければモック（中身を記録するだけ）、あれば送る。</summary>
public abstract class WebhookNotifier(HttpClient http) : INotifier
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        WriteIndented = true,
    };

    public abstract NotificationChannel Channel { get; }
    public abstract bool Enabled { get; }
    protected abstract bool Live { get; }
    protected abstract string RecipientLabel { get; }
    protected abstract string BuildPayload(AlertMessage message);
    protected abstract HttpRequestMessage BuildRequest(string payload);

    public async Task<Notification> SendAsync(AlertMessage message, CancellationToken ct = default)
    {
        var payload = BuildPayload(message);
        var n = new Notification
        {
            Channel = Channel,
            Title = message.Title,
            Body = message.Text(""),
            Recipient = RecipientLabel,
            Payload = payload,
            Status = NotificationStatus.Mock,
        };
        if (!Live) return n;

        try
        {
            using var request = BuildRequest(payload);
            using var response = await http.SendAsync(request, ct);
            if (response.IsSuccessStatusCode)
            {
                n.Status = NotificationStatus.Sent;
            }
            else
            {
                n.Status = NotificationStatus.Failed;
                n.Error = $"HTTP {(int)response.StatusCode}";
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            n.Status = NotificationStatus.Failed;
            n.Error = ex.Message;
        }

        return n;
    }
}

/// <summary>Slack の Incoming Webhook。Notify:SlackWebhookUrl がなければモック。</summary>
public sealed class SlackNotifier(HttpClient http, IOptions<NotifyOptions> options) : WebhookNotifier(http)
{
    public override NotificationChannel Channel => NotificationChannel.Slack;
    public override bool Enabled => options.Value.SlackEnabled;
    protected override bool Live => options.Value.SlackLive;
    protected override string RecipientLabel => "Slack（Incoming Webhook）";

    protected override string BuildPayload(AlertMessage m)
    {
        var url = options.Value.PublicBaseUrl.TrimEnd('/') + "/orders/plan";
        var payload = new
        {
            text = m.Title,
            blocks = new object[]
            {
                new { type = "header", text = new { type = "plain_text", text = $":warning: 要発注: {m.ProductName}" } },
                new
                {
                    type = "section",
                    fields = new object[]
                    {
                        new { type = "mrkdwn", text = $"*いまの在庫*\n{m.Stock} {m.Unit}" },
                        new { type = "mrkdwn", text = $"*発注点*\n{m.ReorderPoint} {m.Unit}" },
                        new { type = "mrkdwn", text = $"*発注の目安*\n{m.SuggestedQuantity} {m.Unit}" },
                        new { type = "mrkdwn", text = $"*仕入先*\n{m.SupplierName}" },
                    },
                },
                new { type = "section", text = new { type = "mrkdwn", text = $"<{url}|発注リストを開く>" } },
            },
        };
        return JsonSerializer.Serialize(payload, Json);
    }

    protected override HttpRequestMessage BuildRequest(string payload) =>
        new(HttpMethod.Post, options.Value.SlackWebhookUrl)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
}

/// <summary>
/// Chatwork。Chatwork には Slack のような「URL だけで送れる Webhook」がないため、API（メッセージ投稿）で送る。
/// Notify:ChatworkRoomId と Notify:ChatworkApiToken がなければモック。
/// </summary>
public sealed class ChatworkNotifier(HttpClient http, IOptions<NotifyOptions> options) : WebhookNotifier(http)
{
    public override NotificationChannel Channel => NotificationChannel.Chatwork;
    public override bool Enabled => options.Value.ChatworkEnabled;
    protected override bool Live => options.Value.ChatworkLive;
    protected override string RecipientLabel =>
        string.IsNullOrWhiteSpace(options.Value.ChatworkRoomId) ? "Chatwork（ルーム未設定）" : $"Chatwork ルーム {options.Value.ChatworkRoomId}";

    /// <summary>送る本文（[info][title] で囲むと、Chatwork で枠つきで表示される）。</summary>
    public static string MessageBody(AlertMessage m, string baseUrl) =>
        $"[info][title]{m.Title}[/title]{m.Text(baseUrl).TrimEnd()}[/info]";

    protected override string BuildPayload(AlertMessage m) =>
        "body=" + Uri.EscapeDataString(MessageBody(m, options.Value.PublicBaseUrl));

    protected override HttpRequestMessage BuildRequest(string payload)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.chatwork.com/v2/rooms/{Uri.EscapeDataString(options.Value.ChatworkRoomId ?? "")}/messages")
        {
            Content = new StringContent(payload, Encoding.UTF8),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
        request.Headers.Add("X-ChatWorkToken", options.Value.ChatworkApiToken);
        return request;
    }
}
