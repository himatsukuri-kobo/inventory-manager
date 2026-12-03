using System.Globalization;
using InventoryManager.Models;

namespace InventoryManager.Services;

/// <summary>画面に出す書き方（金額・日時）。</summary>
public static class Fmt
{
    private static readonly CultureInfo Ja = new("ja-JP");
    private static readonly string[] Week = ["日", "月", "火", "水", "木", "金", "土"];

    public static string Yen(int amount) => amount.ToString("#,0", CultureInfo.InvariantCulture) + "円";

    public static string Num(int n) => n.ToString("#,0", CultureInfo.InvariantCulture);

    public static string Date(DateOnly d) => $"{d.Month}/{d.Day}（{Week[(int)d.DayOfWeek]}）";

    public static string DateLong(DateOnly d) => $"{d.Year}年{d.Month}月{d.Day}日（{Week[(int)d.DayOfWeek]}）";

    public static string DateTime(DateTime t) => $"{t.Month}/{t.Day}（{Week[(int)t.DayOfWeek]}）{t.ToString("HH:mm", Ja)}";

    public static string Time(DateTime t) => t.ToString("HH:mm", Ja);

    /// <summary>+3 / −2 のように符号つき（マイナスは全角のマイナス記号で読みやすく）。</summary>
    public static string Signed(int n) => n > 0 ? "+" + Num(n) : n < 0 ? "−" + Num(-n) : "±0";

    public static string MovementClass(MovementType t) => t switch
    {
        MovementType.Receive => "mv-in",
        MovementType.Use or MovementType.Sale => "mv-out",
        MovementType.Waste => "mv-waste",
        _ => "mv-adjust",
    };
}
