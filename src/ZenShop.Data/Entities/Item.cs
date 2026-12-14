namespace ZenShop.Data.Entities;

public class Item
{
    /// <summary>Internal identity; used for keyset pagination.</summary>
    public long Id { get; set; }

    public int SellerId { get; set; }
    public Seller Seller { get; set; } = null!;

    /// <summary>Globally unique. About 1% contain characters that need URL escaping.</summary>
    public required string Sku { get; set; }

    public required string Title { get; set; }
    public decimal Price { get; set; }
    public ItemStatus Status { get; set; }

    /// <summary>UTC.</summary>
    public DateTime ListedAt { get; set; }

    /// <summary>UTC, &gt;= ListedAt. Becomes the sitemap &lt;lastmod&gt;.</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>UTC. Set when sold, expired or delisted.</summary>
    public DateTime? ClosedAt { get; set; }
}
