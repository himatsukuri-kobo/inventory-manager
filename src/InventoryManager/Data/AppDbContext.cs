using InventoryManager.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<StockAlert> StockAlerts => Set<StockAlert>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<Product>(e =>
        {
            e.HasIndex(p => p.Name).IsUnique();
            e.HasOne(p => p.Supplier).WithMany(s => s.Products).HasForeignKey(p => p.SupplierId).OnDelete(DeleteBehavior.Restrict);
            // DB の側でもマイナス在庫を止める（アプリの確認をすり抜けても、ここで弾く）
            e.ToTable(t => t.HasCheckConstraint("CK_Products_Stock_NotNegative", "\"Stock\" >= 0"));
        });

        builder.Entity<StockMovement>(e =>
        {
            e.HasIndex(m => new { m.ProductId, m.OccurredAt });
            e.HasIndex(m => m.OccurredAt);
            e.Property(m => m.Actor).HasMaxLength(60);
            e.Property(m => m.Note).HasMaxLength(200);
        });

        builder.Entity<StockAlert>(e =>
        {
            // 同じ商品で「続いているアラート」は1件だけ（同時に記録されても2件にならない）
            e.HasIndex(a => a.ProductId).IsUnique().HasFilter("\"ResolvedAt\" IS NULL");
            e.HasIndex(a => a.CreatedAt);
        });

        builder.Entity<PurchaseOrder>(e =>
        {
            e.HasIndex(o => o.Number).IsUnique();
            e.HasIndex(o => o.Status);
            e.HasOne(o => o.Supplier).WithMany().HasForeignKey(o => o.SupplierId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<PurchaseOrderLine>(e =>
        {
            e.HasOne(l => l.PurchaseOrder).WithMany(o => o.Lines).HasForeignKey(l => l.PurchaseOrderId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<Notification>(e =>
        {
            e.HasIndex(n => new { n.Channel, n.CreatedAt });
        });
    }
}
