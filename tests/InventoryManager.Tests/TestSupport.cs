using InventoryManager.Data;
using InventoryManager.Models;
using InventoryManager.Services;
using InventoryManager.Services.Notifications;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace InventoryManager.Tests;

/// <summary>「今」を自由に決められる TimeProvider。</summary>
public sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;
    public override DateTimeOffset GetUtcNow() => UtcNow;
}

/// <summary>
/// テスト用の SQLite データベース。本物と同じマイグレーションを当てる。
/// 既定はメモリ上。ファイルを指定すると、複数の接続から同時に書き込める（同時出庫のテスト用）。
/// </summary>
public sealed class TestDb : IDbContextFactory<AppDbContext>, IDisposable
{
    /// <summary>テストでの「今」: 2026-12-08（火）9:00（日本時間）。</summary>
    public static readonly DateTime Now = new(2026, 12, 8, 9, 0, 0);

    public static readonly Actor Admin = new("森（店長）", true);
    public static readonly Actor Staff = new("佐藤（スタッフ）", false);

    private readonly SqliteConnection? _keepAlive;
    private readonly string _connectionString;
    private readonly string? _filePath;

    public FixedTimeProvider Time { get; }
    public ShopClock Clock { get; }
    public InventoryEvents Events { get; } = new();
    public NotifyOptions Notify { get; } = new() { EmailTo = "owner@example.com", PublicBaseUrl = "https://demo.example.com" };
    public List<INotifier> Notifiers { get; }

    public TestDb(bool useFile = false)
    {
        if (useFile)
        {
            _filePath = Path.Combine(Path.GetTempPath(), $"inventory-test-{Guid.NewGuid():N}.db");
            _connectionString = $"Data Source={_filePath};Pooling=False;Default Timeout=60";
        }
        else
        {
            _connectionString = $"Data Source=test-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";
            _keepAlive = new SqliteConnection(_connectionString);
            _keepAlive.Open();
        }

        Time = new FixedTimeProvider(new DateTimeOffset(Now, TimeSpan.FromHours(9)));
        Clock = new ShopClock(Time, "Asia/Tokyo");

        var opts = Options.Create(Notify);
        var http = new HttpClient(new NoNetworkHandler());
        Notifiers = [new InAppNotifier(opts), new EmailOutboxNotifier(opts), new SlackNotifier(http, opts), new ChatworkNotifier(http, opts)];

        using var db = CreateDbContext();
        db.Database.Migrate();
        if (useFile) db.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
    }

    public AppDbContext CreateDbContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(_connectionString).Options);

    public NotificationDispatcher Dispatcher => new(Notifiers, this, Clock, Events, NullLogger<NotificationDispatcher>.Instance);

    public InventoryService Inventory => new(this, Clock, Events, Dispatcher, Options.Create(new ShopOptions { Name = "テストカフェ" }));

    public OrderService Orders => new(this, Clock, Inventory, Events);

    public StocktakeService Stocktake => new(this, Inventory);

    public CatalogService Catalog => new(this, Inventory, Events);

    public int AddSupplier(string name = "テスト商事", int leadTimeDays = 2, int sortOrder = 0)
    {
        using var db = CreateDbContext();
        var s = new Supplier { Name = name, LeadTimeDays = leadTimeDays, OrderMethod = OrderMethod.Email, Email = "order@example.com", SortOrder = sortOrder };
        db.Suppliers.Add(s);
        db.SaveChanges();
        return s.Id;
    }

    /// <summary>商品を足す。初めの在庫は「開始時の棚卸」の記録として入れる（在庫 = 記録の合計 を保つ）。</summary>
    public int AddProduct(string name, int supplierId, int stock, int reorderPoint = 3, int target = 10, int lot = 1, int price = 100, bool active = true)
    {
        using var db = CreateDbContext();
        var p = new Product
        {
            Name = name, Category = "テスト", Unit = "個", SupplierId = supplierId, ReorderPoint = reorderPoint,
            TargetStock = target, OrderLot = lot, UnitPrice = price, Stock = stock, IsActive = active,
        };
        db.Products.Add(p);
        db.SaveChanges();
        if (stock > 0)
        {
            db.StockMovements.Add(new StockMovement { ProductId = p.Id, Type = MovementType.Adjust, Delta = stock, StockAfter = stock, OccurredAt = Now.AddDays(-1), Actor = "テスト" });
            db.SaveChanges();
        }

        return p.Id;
    }

    public int StockOf(int productId)
    {
        using var db = CreateDbContext();
        return db.Products.Where(p => p.Id == productId).Select(p => p.Stock).Single();
    }

    public int MovementSum(int productId)
    {
        using var db = CreateDbContext();
        return db.StockMovements.Where(m => m.ProductId == productId).Sum(m => m.Delta);
    }

    public void Dispose()
    {
        _keepAlive?.Dispose();
        if (_filePath is not null)
        {
            SqliteConnection.ClearAllPools();
            foreach (var f in new[] { _filePath, _filePath + "-wal", _filePath + "-shm" })
            {
                try { File.Delete(f); } catch (IOException) { }
            }
        }
    }
}

/// <summary>テストから外のサービスに出ていかないようにする（呼ばれたら失敗させる）。</summary>
public sealed class NoNetworkHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => throw new InvalidOperationException("テスト中に外部へ送ろうとしました: " + request.RequestUri);
}

/// <summary>送った中身を記録して、決まった応答を返す（外部には出ない）。</summary>
public sealed class RecordingHandler(System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        return new HttpResponseMessage(status);
    }
}
