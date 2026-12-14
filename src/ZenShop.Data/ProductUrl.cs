namespace ZenShop.Data;

/// <summary>Builds and parses product URLs of the form <c>/product/p/{sellerId}:{sku}</c>.</summary>
public static class ProductUrl
{
    public const string PathPrefix = "/product/p/";

    /// <summary>
    /// Path with the SKU percent-encoded (RFC 3986: everything but A-Z a-z 0-9 - _ . ~ is escaped,
    /// non-ASCII as UTF-8). e.g. <c>/product/p/10482:AB12%20XK9%260031</c>.
    /// </summary>
    public static string Path(int sellerId, string sku) => $"{PathPrefix}{sellerId}:{Uri.EscapeDataString(sku)}";

    /// <summary>Absolute URL; <paramref name="baseUrl"/> like <c>https://zenplus.example</c>.</summary>
    public static string Absolute(string baseUrl, int sellerId, string sku) => baseUrl.TrimEnd('/') + Path(sellerId, sku);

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
