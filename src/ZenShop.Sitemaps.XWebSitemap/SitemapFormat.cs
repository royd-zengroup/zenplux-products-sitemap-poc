using ZenShop.Sitemaps.Common;

/// <param name="PartSize">
/// Items per file part (closed ones included). Fixed per format, so an item always stays in the same file.
/// localized: 2 &lt;url&gt; per product. With this mock's URLs (~0.8 KB per entry) 20,000 items give at most 40,000 URLs
/// and ~32 MB. Live-site URLs are longer (~1.15 KB per entry: UUID SKUs, longer slugs), which would put 20,000 items at
/// ~46 MB, close to the 50 MB limit: use 16,000 for production. verify reports any file over the limits.
/// </param>
/// <param name="Details">Whether files need the items' titles and main images.</param>
internal sealed record SitemapFormat(string Name, int PartSize, bool Details)
{
    public static readonly SitemapFormat Basic = new("basic", SitemapPaths.MaxUrlsPerFile, false);
    public static readonly SitemapFormat Localized = new("localized", 20_000, true);

    public static SitemapFormat Parse(string? name) => name?.ToLowerInvariant() switch
    {
        null or "basic" => Basic,
        "localized" => Localized,
        _ => throw new ArgumentException($"Unknown --format '{name}'. Use basic or localized."),
    };
}
