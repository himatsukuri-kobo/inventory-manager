namespace InventoryManager.Models;

/// <summary>通知の行き先。</summary>
public enum NotificationChannel
{
    /// <summary>画面のお知らせ（いつも出す）</summary>
    InApp = 0,
    Email = 1,
    Slack = 2,
    Chatwork = 3,
}

public enum NotificationStatus
{
    /// <summary>画面に出した</summary>
    Shown = 0,

    /// <summary>送信箱に残した（メールは実際には送っていない）</summary>
    Outbox = 1,

    /// <summary>モック: 送る中身だけ記録した（Webhook の URL が設定されていない）</summary>
    Mock = 2,

    /// <summary>実際に送った</summary>
    Sent = 3,

    /// <summary>送れなかった</summary>
    Failed = 4,
}

/// <summary>出した通知の記録。画面のお知らせ・メールの送信箱・Slack/Chatwork に送った中身を1つの表に残す。</summary>
public class Notification
{
    public long Id { get; set; }

    public NotificationChannel Channel { get; set; }

    public NotificationStatus Status { get; set; }

    public DateTime CreatedAt { get; set; }

    public string Title { get; set; } = "";

    public string Body { get; set; } = "";

    /// <summary>宛先（メールアドレス、Slack のチャンネル、Chatwork のルームなど）。</summary>
    public string? Recipient { get; set; }

    /// <summary>Webhook に送る（送った）中身。</summary>
    public string? Payload { get; set; }

    public string? Error { get; set; }

    public int? AlertId { get; set; }

    public int? ProductId { get; set; }

    /// <summary>画面のお知らせを読んだか。</summary>
    public bool IsRead { get; set; }
}
