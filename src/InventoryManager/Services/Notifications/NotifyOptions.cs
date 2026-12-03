namespace InventoryManager.Services.Notifications;

/// <summary>
/// 通知の設定（appsettings の "Notify"）。
/// 画面のお知らせはいつも出す。メールは送信箱に残す。Slack / Chatwork は URL（トークン）がなければ「モック」（送る中身を記録するだけ）。
/// URL・トークンはファイルに書かず、環境変数（Notify__SlackWebhookUrl など）かユーザーシークレットで渡す。
/// </summary>
public sealed class NotifyOptions
{
    public bool EmailEnabled { get; set; } = true;
    public string EmailTo { get; set; } = "owner@example.com";

    public bool SlackEnabled { get; set; } = true;
    public string? SlackWebhookUrl { get; set; }

    public bool ChatworkEnabled { get; set; } = true;
    public string? ChatworkRoomId { get; set; }
    public string? ChatworkApiToken { get; set; }

    /// <summary>通知の本文に入れる、このアプリの URL。</summary>
    public string PublicBaseUrl { get; set; } = "http://localhost:5232";

    public bool SlackLive => !string.IsNullOrWhiteSpace(SlackWebhookUrl);
    public bool ChatworkLive => !string.IsNullOrWhiteSpace(ChatworkRoomId) && !string.IsNullOrWhiteSpace(ChatworkApiToken);
}

/// <summary>発注点アラートの中身（どの通知先にも同じ内容を、それぞれの書き方で送る）。</summary>
public sealed record AlertMessage(
    int AlertId,
    int ProductId,
    string ProductName,
    string Category,
    string Unit,
    int Stock,
    int ReorderPoint,
    int SuggestedQuantity,
    string SupplierName,
    DateTime CreatedAt,
    string ShopName)
{
    public string Title => $"【要発注】{ProductName}（残り {Stock} {Unit}）";

    public string Text(string baseUrl) =>
        $"""
        {ProductName} の在庫が発注点を下回りました。
        ・いまの在庫: {Stock} {Unit}（発注点 {ReorderPoint} {Unit}）
        ・発注の目安: {SuggestedQuantity} {Unit}（仕入先: {SupplierName}）
        発注リスト: {baseUrl.TrimEnd('/')}/orders/plan
        """;
}
