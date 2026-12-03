using System.Text;
using InventoryManager.Services;

namespace InventoryManager.Tests;

public class CsvExporterTests
{
    [Fact]
    public void Excelで文字化けしないようBOMを付ける()
    {
        var bytes = CsvExporter.ToBytes("仕入先\r\n");
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal("仕入先\r\n", Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3));
    }

    [Theory]
    [InlineData("牛乳 1L", "牛乳 1L")]
    [InlineData("袋(1kg),業務用", "\"袋(1kg),業務用\"")]
    [InlineData("ブレンド \"こもれび\"", "\"ブレンド \"\"こもれび\"\"\"")]
    [InlineData("1行目\n2行目", "\"1行目\n2行目\"")]
    [InlineData("", "")]
    public void カンマや引用符や改行はクォートで囲む(string value, string expected)
    {
        Assert.Equal(expected, CsvExporter.Escape(value));
    }

    [Theory]
    [InlineData("=SUM(A1:A2)", "'=SUM(A1:A2)")]
    [InlineData("+81", "'+81")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData("-1+2", "'-1+2")]
    [InlineData("-3", "-3")]          // ただのマイナスの数はそのまま
    public void 式として動く書き出しは無害にする(string value, string expected)
    {
        Assert.Equal(expected, CsvExporter.Escape(value));
    }

    [Fact]
    public void 発注リストを仕入先ごとに1行ずつ出す()
    {
        var item1 = new PlanItem(1, "ブレンド豆「こもれび」", "コーヒー豆", "袋(1kg)", 1, "まめのき珈琲, 本店", 1, 1, 4, 10, 2, 0, 3200);
        var item2 = new PlanItem(2, "牛乳 1L", "乳製品", "本", 2, "みどり乳業", 2, 9, 12, 30, 6, 0, 230);
        var groups = new[]
        {
            new SupplierGroup(1, "まめのき珈琲, 本店", [new OrderSuggestion(item1, 10)]),
            new SupplierGroup(2, "みどり乳業", [new OrderSuggestion(item2, 24)]),
        };

        var lines = CsvExporter.OrderList(groups).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lines.Length);
        Assert.Equal(string.Join(",", CsvExporter.OrderListHeader), lines[0]);
        Assert.Equal("\"まめのき珈琲, 本店\",コーヒー豆,ブレンド豆「こもれび」,袋(1kg),1,4,10,0,2,10,3200,32000", lines[1]);
        Assert.Equal("みどり乳業,乳製品,牛乳 1L,本,9,12,30,0,6,24,230,5520", lines[2]);
    }
}
