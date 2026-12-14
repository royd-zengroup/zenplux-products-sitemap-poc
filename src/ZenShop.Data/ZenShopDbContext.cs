using Microsoft.EntityFrameworkCore;
using ZenShop.Data.Entities;

namespace ZenShop.Data;

public class ZenShopDbContext(DbContextOptions<ZenShopDbContext> options) : DbContext(options)
{
    public DbSet<Seller> Sellers => Set<Seller>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<ShopState> ShopStates => Set<ShopState>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Seller>(e =>
        {
            e.ToTable("seller");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => x.Shop);
        });

        b.Entity<Item>(e =>
        {
            e.ToTable("item");
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.Sku).HasMaxLength(64);
            e.Property(x => x.Title).HasMaxLength(200);
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.HasOne(x => x.Seller).WithMany(x => x.Items).HasForeignKey(x => x.SellerId);

            e.HasIndex(x => x.Sku).IsUnique();
            e.HasIndex(x => new { x.Status, x.Id });       // keyset reads of listed items
            e.HasIndex(x => new { x.Status, x.ListedAt }); // date-partitioned sitemaps
            e.HasIndex(x => x.UpdatedAt);
            // SellerId index is created by convention for the FK.
        });

        b.Entity<ShopState>(e =>
        {
            e.ToTable("shop_state");
            e.HasKey(x => x.Shop);
        });
    }
}
