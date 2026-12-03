namespace InventoryManager.Services;

/// <summary>
/// お店の現地時間を返す時計。サーバーが UTC（Docker など）でも、入出庫はお店の時間で扱う。
/// テストでは TimeProvider を差し替えて「今」を固定する。
/// </summary>
public sealed class ShopClock
{
    private readonly TimeProvider _timeProvider;
    private readonly TimeZoneInfo _timeZone;

    public ShopClock(TimeProvider timeProvider, string? timeZoneId = "Asia/Tokyo")
    {
        _timeProvider = timeProvider;
        _timeZone = FindTimeZone(timeZoneId);
    }

    public DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(_timeProvider.GetUtcNow().UtcDateTime, _timeZone);

    public DateOnly Today => DateOnly.FromDateTime(Now);

    private static TimeZoneInfo FindTimeZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Local;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Local;
        }
    }
}

/// <summary>お店の情報（発注書の「発注元」に出す）。appsettings の "Shop"。</summary>
public sealed class ShopOptions
{
    public string Name { get; set; } = "カフェ こもれび";
    public string Address { get; set; } = "";
    public string Phone { get; set; } = "";
    public string TimeZone { get; set; } = "Asia/Tokyo";
}
