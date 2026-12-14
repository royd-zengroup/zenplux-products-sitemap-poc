namespace ZenShop.Data.Entities;

/// <summary>Which website a seller's products are listed on. Stored as smallint on <see cref="Seller.Shop"/>.</summary>
public enum Shop : short
{
    ZenLuxe = 1,
    ZenPlus = 2,
}

public static class ShopParser
{
    /// <summary>Parses "zenluxe" / "zenplus" (case-insensitive).</summary>
    public static Shop Parse(string value) =>
        Enum.TryParse<Shop>(value, ignoreCase: true, out var shop) && Enum.IsDefined(shop)
            ? shop
            : throw new ArgumentException($"Unknown shop '{value}'. Use zenluxe or zenplus.");

    /// <summary>Lower-case name used in folders and CLI arguments: "zenluxe" / "zenplus".</summary>
    public static string Slug(this Shop shop) => shop.ToString().ToLowerInvariant();
}
