using System.Globalization;
using System.Net;
using System.Text;

namespace InventoryManager.Services;

/// <summary>
/// 在庫の推移の小さな折れ線（SVG。外部の JS ライブラリなし）。
/// ・1本の線は1色（ブランド色）。発注点は灰色の点線で、色だけに頼らず線の形で区別する
/// ・縦軸は 0 から（在庫が少ないことを大きく見せすぎない）
/// ・各日の点にカーソルを置くと、日付と在庫が出る（title）。同じ数字は表でも見られる（画面の「表で見る」）
/// </summary>
public static class Sparkline
{
    public const int Width = 168;
    public const int Height = 40;
    private const int PadX = 5;
    private const int PadY = 5;

    public static (double X, double Y)[] Points(IReadOnlyList<int> values, int reorderPoint, out double reorderY)
    {
        var max = Math.Max(1, Math.Max(values.Count == 0 ? 0 : values.Max(), reorderPoint));
        var plotW = Width - PadX * 2;
        var plotH = Height - PadY * 2;
        double Y(int v) => PadY + plotH - (double)Math.Max(0, v) / max * plotH;
        reorderY = Y(reorderPoint);
        var step = values.Count > 1 ? (double)plotW / (values.Count - 1) : 0;
        return values.Select((v, i) => (PadX + i * step, Y(v))).ToArray();
    }

    /// <param name="values">古い順の値（最後が今日）</param>
    /// <param name="firstDay">最初の値の日付</param>
    public static string Svg(IReadOnlyList<int> values, int reorderPoint, DateOnly firstDay, string unit, string label)
    {
        var ci = CultureInfo.InvariantCulture;
        string F(double d) => d.ToString("0.#", ci);
        var points = Points(values, reorderPoint, out var ry);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg class=\"spark\" viewBox=\"0 0 {Width} {Height}\" width=\"{Width}\" height=\"{Height}\" role=\"img\" aria-label=\"{WebUtility.HtmlEncode(label)}\">");
        // 発注点（点線）
        sb.Append(ci, $"<line class=\"spark-ref\" x1=\"{PadX}\" x2=\"{Width - PadX}\" y1=\"{F(ry)}\" y2=\"{F(ry)}\"><title>発注点 {reorderPoint} {WebUtility.HtmlEncode(unit)}</title></line>");
        if (points.Length > 0)
        {
            sb.Append("<polyline class=\"spark-line\" points=\"");
            sb.AppendJoin(' ', points.Select(p => $"{F(p.X)},{F(p.Y)}"));
            sb.Append("\"/>");
            var last = points[^1];
            sb.Append(ci, $"<circle class=\"spark-end\" cx=\"{F(last.X)}\" cy=\"{F(last.Y)}\" r=\"3.5\"/>");
            // カーソルを置く当たり判定（点より大きく、見えない）
            for (var i = 0; i < points.Length; i++)
            {
                var day = firstDay.AddDays(i);
                sb.Append(ci, $"<circle class=\"spark-hit\" cx=\"{F(points[i].X)}\" cy=\"{F(points[i].Y)}\" r=\"6\"><title>{day.Month}/{day.Day}: {values[i]} {WebUtility.HtmlEncode(unit)}</title></circle>");
            }
        }

        sb.Append("</svg>");
        return sb.ToString();
    }
}
