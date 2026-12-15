using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Generation;

/// <summary>
/// Product titles like the live sites': brand, line, category, model code, colour, material, target.
/// e.g. "Louis Vuitton Damier Clifton Tote Bag Shoulder Bag N51149 Brown PVC Leather Women".
/// Derived from the SKU number by hashing, so titles are deterministic and don't use the seed's random stream
/// (adding them left every other generated value unchanged). About 2% contain Japanese, which slugs drop.
/// </summary>
public static class TitleGenerator
{
    private static readonly string[] LuxeBrands =
    [
        "Louis Vuitton", "Chanel", "Hermes", "Gucci", "Prada", "Christian Dior", "Celine", "Fendi", "Bottega Veneta",
        "Saint Laurent", "Rolex", "Omega", "Cartier", "Tiffany & Co.", "Burberry", "Loewe", "Goyard", "Balenciaga",
        "Salvatore Ferragamo", "Bvlgari", "Van Cleef & Arpels", "Chloe", "Miu Miu", "Givenchy",
    ];
    private static readonly string[] PlusBrands =
    [
        "Sony", "Nintendo", "Canon", "Nikon", "Fujifilm", "Seiko", "Casio", "Citizen", "Asics", "Onitsuka Tiger",
        "Comme des Garcons", "Issey Miyake", "Porter", "Bandai", "Tamiya", "Sanrio", "Studio Ghibli", "Uniqlo",
        "Muji", "Shiseido", "Kenzo", "Yohji Yamamoto", "Sacai", "Visvim", "Neighborhood", "Kapital",
    ];
    private static readonly string[] Lines =
    [
        "Monogram", "Damier", "Classic", "Vintage", "Limited Edition", "Signature", "Heritage", "Original", "Pro",
        "Mini", "Large", "Collector's", "Anniversary", "Studio", "Sport", "Deluxe", "",
    ];
    private static readonly string[] Categories =
    [
        "Tote Bag", "Shoulder Bag", "Handbag", "Crossbody Bag", "Backpack", "Clutch", "Long Wallet", "Bifold Wallet",
        "Card Case", "Key Case", "Wristwatch", "Chronograph Watch", "Necklace", "Bracelet", "Ring", "Earrings",
        "Sneakers", "Loafers", "Boots", "Scarf", "Sunglasses", "Belt", "Jacket", "Coat", "T-Shirt", "Hoodie",
        "Mirrorless Camera", "Camera Lens", "Game Console", "Figure", "Plush Toy", "Model Kit",
    ];
    private static readonly string[] Colors =
        ["Black", "Brown", "Beige", "White", "Red", "Navy", "Blue", "Green", "Pink", "Gray", "Gold", "Silver", "Ivory", "Multicolor"];
    private static readonly string[] Materials =
    [
        "PVC Leather", "Calfskin Leather", "Lambskin", "Canvas", "Nylon", "Denim", "Suede", "Stainless Steel",
        "18K Yellow Gold", "Platinum", "Sterling Silver", "Cotton", "Wool", "Cashmere", "Plastic", "Aluminum",
    ];
    private static readonly string[] Targets = ["Women", "Men", "Unisex", "Kids", ""];
    private static readonly string[] Japanese = ["ヴィンテージ", "限定", "美品", "新品", "正規品"];

    public static string For(Shop shop, long skuNumber)
    {
        var h = Mix((ulong)skuNumber * 2 + (ulong)shop);
        string Pick(string[] list) { var v = list[(int)(h % (ulong)list.Length)]; h = Mix(h); return v; }

        var brand = Pick(shop == Shop.ZenLuxe ? LuxeBrands : PlusBrands);
        var line = Pick(Lines);
        var category = Pick(Categories);
        var second = h % 4 == 0 ? Pick(Categories) : ""; h = Mix(h); // "Tote Bag Shoulder Bag"
        var code = $"{(char)('A' + (int)(h % 26))}{(char)('A' + (int)(h / 26 % 26))}{h / 676 % 100000:D5}"; h = Mix(h);
        var color = Pick(Colors);
        var material = Pick(Materials);
        var target = Pick(Targets);
        var japanese = h % 50 == 0 ? Pick(Japanese) : "";
        return string.Join(' ', new[] { brand, line, category, second == category ? "" : second, code, color, material, target, japanese }
            .Where(p => p.Length > 0));
    }

    // SplitMix64 finalizer: a good, cheap 64-bit hash.
    private static ulong Mix(ulong x)
    {
        x += 0x9E3779B97F4A7C15;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EB;
        return x ^ (x >> 31);
    }
}
