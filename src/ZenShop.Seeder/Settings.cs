using ZenShop.Data.Entities;

namespace ZenShop.Seeder;

/// <summary>Per-shop settings (appsettings.json "Shops:ZenLuxe" / "Shops:ZenPlus").</summary>
public sealed class ShopSettings
{
    public int Items { get; set; }
    public int Sellers { get; set; }
    /// <summary>Seller IDs are FirstSellerId .. FirstSellerId + Sellers - 1. Ranges of the two shops must not overlap.</summary>
    public int FirstSellerId { get; set; }
    public int RandomSeed { get; set; }
    /// <summary>Where ZenShop.Web serves this shop locally; used by verify-web.</summary>
    public string WebUrl { get; set; } = "";
}

/// <summary>appsettings.json "Seed".</summary>
public sealed class SeedSettings
{
    /// <summary>Share of SKUs containing characters that need URL escaping. 0 disables.</summary>
    public double OddSkuRate { get; set; } = 0.01;
    /// <summary>ListedAt is spread over this many days before "now".</summary>
    public int Days { get; set; } = 21;
    /// <summary>&gt;1 weights ListedAt toward recent days (age = Days * u^RecentBias).</summary>
    public double RecentBias { get; set; } = 1.5;
    /// <summary>Zipf exponent for items per seller: higher = a few very big sellers.</summary>
    public double SellerSkew { get; set; } = 0.9;
    public StatusMix StatusMix { get; set; } = new();
    /// <summary>Items older than ExpireAfterDays that are closed (the rest stay Listed).</summary>
    public double ClosedShareOfOldItems { get; set; } = 0.9;
    /// <summary>Listed items whose price changed after listing (UpdatedAt &gt; ListedAt).</summary>
    public double PriceChangeRate { get; set; } = 0.1;
    public int ExpireAfterDays { get; set; } = 14;
    public int BatchSize { get; set; } = 50_000;
    /// <summary>Optional fixed "now" (ISO 8601; without an offset it is JST). Default: today 00:00 JST.</summary>
    public string? Now { get; set; }
}

public sealed class StatusMix
{
    public double Listed { get; set; } = 0.75;
    public double Sold { get; set; } = 0.17;
    public double Expired { get; set; } = 0.06;
    public double Delisted { get; set; } = 0.02;
}

/// <summary>appsettings.json "Simulate": rates per simulated day.</summary>
public sealed class SimulateSettings
{
    /// <summary>New items per day as a share of the listed count (1/14 ≈ 0.0714).</summary>
    public double NewItemRate { get; set; } = 1.0 / 14;
    /// <summary>Share of listed items sold per day.</summary>
    public double SellRate { get; set; } = 0.015;
    public double DelistRate { get; set; } = 0.002;
    public double PriceChangeRate { get; set; } = 0.01;
}

public sealed record ShopContext(Shop Shop, ShopSettings Settings);
