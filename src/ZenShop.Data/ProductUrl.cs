namespace ZenShop.Data;

/// <summary>
/// Builds and parses product URLs. Two forms:
/// <c>/product/p/{sellerId}:{sku}</c> (the original PoC form) and the localized form of the live sites,
/// <c>/{lang}/{slug}/p/{sellerId}:{sku}</c>, e.g. <c>/en/louis-vuitton-damier-tote-bag-n51149-brown-women/p/10482:AB12-XK9-0031</c>.
/// </summary>
public static class ProductUrl
{
    public const string LocalizedMarker = "/p/";
    public const int MaxSlugLength = 120;

    public const string PathPrefix = "/product/p/";

    /// <summary>
    /// Path with the SKU percent-encoded (RFC 3986: everything but A-Z a-z 0-9 - _ . ~ is escaped,
    /// non-ASCII as UTF-8). e.g. <c>/product/p/10482:AB12%20XK9%260031</c>.
    /// </summary>
    public static string Path(int sellerId, string sku) => $"{PathPrefix}{sellerId}:{Uri.EscapeDataString(sku)}";

    /// <summary>Absolute URL; <paramref name="baseUrl"/> like <c>https://zenplus.example</c>.</summary>
    public static string Absolute(string baseUrl, int sellerId, string sku) => baseUrl.TrimEnd('/') + Path(sellerId, sku);

    /// <summary>Localized path: <c>/{lang}/{slug}/p/{sellerId}:{escaped sku}</c>.</summary>
    public static string LocalizedPath(SiteLanguage lang, string slug, int sellerId, string sku) =>
        $"/{lang.PathSegment}/{slug}{LocalizedMarker}{sellerId}:{Uri.EscapeDataString(sku)}";

    public static string LocalizedAbsolute(string baseUrl, SiteLanguage lang, string slug, int sellerId, string sku) =>
        baseUrl.TrimEnd('/') + LocalizedPath(lang, slug, sellerId, sku);

    /// <summary>
    /// URL slug from a title: lower-case ASCII letters and digits, everything else becomes '-', repeats collapsed,
    /// at most <see cref="MaxSlugLength"/> characters cut at a '-'. Non-ASCII text (e.g. Japanese) is dropped.
    /// "Tiffany &amp; Co. Necklace" becomes "tiffany-co-necklace"; a title with no ASCII letters gives "item".
    /// Only produces characters that need no escaping in a URL.
    /// </summary>
    public static string Slug(string title)
    {
        Span<char> buf = stackalloc char[MaxSlugLength + 1];
        var n = 0;
        var dash = false;
        foreach (var ch in title)
        {
            var c = ch is >= 'A' and <= 'Z' ? (char)(ch + 32) : ch;
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                if (dash && n > 0) { if (n == buf.Length) break; buf[n++] = '-'; }
                dash = false;
                if (n == buf.Length) break;
                buf[n++] = c;
            }
            else dash = true;
        }
        var slug = buf[..n];
        if (slug.Length > MaxSlugLength) // cut at the last '-' that fits
        {
            var cut = slug[..(MaxSlugLength + 1)].LastIndexOf('-');
            slug = slug[..(cut > 0 ? cut : MaxSlugLength)];
        }
        return slug.Length == 0 ? "item" : slug.TrimEnd('-').ToString();
    }

    /// <summary>
    /// Splits a raw localized path <c>/{lang}/{slug}/p/{rest}</c> (still percent-encoded) into its parts.
    /// <paramref name="rest"/> is the part to pass to <see cref="TryParse"/>.
    /// </summary>
    public static bool TrySplitLocalized(string rawPath, out string lang, out string slug, out string rest)
    {
        lang = slug = rest = "";
        if (rawPath.Length < 2 || rawPath[0] != '/') return false;
        var a = rawPath.IndexOf('/', 1);
        if (a < 0) return false;
        var marker = rawPath.IndexOf(LocalizedMarker, a, StringComparison.Ordinal);
        if (marker < 0 || marker == a) return false;
        lang = rawPath[1..a];
        slug = rawPath[(a + 1)..marker];
        if (slug.Contains('/')) return false;
        rest = rawPath[(marker + LocalizedMarker.Length)..];
        return true;
    }

    /// <summary>
    /// Parses the part after <see cref="PathPrefix"/> as it appears on the wire (still percent-encoded).
    /// Splits on the first ':' (raw or encoded as %3A) and fully decodes the SKU, including %2F.
    /// </summary>
    public static bool TryParse(string rawRemainder, out int sellerId, out string sku)
    {
        sellerId = 0;
        sku = "";
        var decoded = Uri.UnescapeDataString(rawRemainder);
        var colon = decoded.IndexOf(':');
        if (colon <= 0 || colon == decoded.Length - 1) return false;
        if (!int.TryParse(decoded.AsSpan(0, colon), System.Globalization.NumberStyles.None, null, out sellerId)) return false;
        sku = decoded[(colon + 1)..];
        return true;
    }
}
