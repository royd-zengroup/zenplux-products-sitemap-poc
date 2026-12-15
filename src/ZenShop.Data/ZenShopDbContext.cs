using Microsoft.EntityFrameworkCore;
using ZenShop.Data.Entities;

namespace ZenShop.Data;

public class ZenShopDbContext(DbContextOptions<ZenShopDbContext> options) : DbContext(options)
{
    private const string JstTimestamp = "timestamp without time zone";

    public DbSet<Seller> Sellers => Set<Seller>();
    public DbSet<Item> Items => Set<Item>();
    public DbSet<ShopState> ShopStates => Set<ShopState>();
    public DbSet<ItemImage> ItemImages => Set<ItemImage>();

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
            e.HasIndex(x => x.ListedAt);                   // all items of one listing day, any status (stable sitemap parts)
            e.HasIndex(x => x.UpdatedAt);
            // SellerId index is created by convention for the FK.

            // JST wall-clock values without a zone, as in production (see Jst).
            e.Property(x => x.ListedAt).HasColumnType(JstTimestamp);
            e.Property(x => x.UpdatedAt).HasColumnType(JstTimestamp);
            e.Property(x => x.ClosedAt).HasColumnType(JstTimestamp);
        });

        b.Entity<ItemImage>(e =>
        {
            // No foreign key: like item rows, images are bulk-loaded and never deleted one by one.
            e.ToTable("item_image");
            e.HasKey(x => new { x.ItemId, x.Position }); // main image lookup: (item_id, position = 0)
            e.Property(x => x.Path).HasMaxLength(160);
        });

        b.Entity<ShopState>(e =>
        {
            e.ToTable("shop_state");
            e.HasKey(x => x.Shop);
            e.Property(x => x.SimulatedNow).HasColumnType(JstTimestamp);
        });
    }
}
