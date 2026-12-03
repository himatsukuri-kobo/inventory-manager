using System.Globalization;
using System.Text;

namespace InventoryManager.Services;

/// <summary>発注リストを CSV にする。Excel でそのまま開けるよう UTF-8（BOM 付き）で出す。</summary>
public static class CsvExporter
{
    public static readonly string[] OrderListHeader =
        ["仕入先", "カテゴリ", "商品", "単位", "現在庫", "発注点", "適正在庫", "発注中", "発注単位", "発注数", "単価", "金額"];

    public static byte[] ToBytes(string text) => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text)];

    public static string OrderList(IEnumerable<SupplierGroup> groups)
    {
        var ci = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        AppendRow(sb, OrderListHeader);
        foreach (var g in groups)
        {
            foreach (var l in g.Lines)
            {
                var i = l.Item;
                AppendRow(sb,
                [
                    g.SupplierName,
                    i.Category,
                    i.Name,
                    i.Unit,
                    i.Stock.ToString(ci),
                    i.ReorderPoint.ToString(ci),
                    i.TargetStock.ToString(ci),
                    i.OnOrder.ToString(ci),
                    i.OrderLot.ToString(ci),
                    l.Quantity.ToString(ci),
                    i.UnitPrice.ToString(ci),
                    l.Amount.ToString(ci),
                ]);
            }
        }

        return sb.ToString();
    }

    public static void AppendRow(StringBuilder sb, IReadOnlyList<string> values)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(Escape(values[i]));
        }

        sb.Append("\r\n");
    }

    /// <summary>
    /// カンマ・改行・ダブルクォートを含む値はクォートで囲む。
    /// 「=」などで始まる値は Excel で式として動かないよう、先頭に ' を付ける（CSV インジェクション対策）。
    /// </summary>
    public static string Escape(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            // 数字のマイナス（-3 など）は式ではないので、そのまま
            if (!(value[0] == '-' && value.Length > 1 && value.Skip(1).All(char.IsAsciiDigit)))
            {
                value = "'" + value;
            }
        }

        return value.IndexOfAny([',', '"', '\r', '\n']) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;
    }
}
