using System.Globalization;
using System.Text.Json;
using Npgsql;
using ZenShop.Data.Entities;

/// <summary>
/// What the last daily-layout run published, so that <c>update</c> can rebuild only what changed since.
/// Kept next to (not inside) the served shop folder: <c>{output}/.{shop}-sitemap-state.json</c>.
/// </summary>
/// <param name="Watermark">Newest item UpdatedAt (JST wall clock) the published files include.</param>
internal sealed record SitemapState(DateTime Watermark, string BaseUrl, bool Gzip, bool Unescaped,
                                    string Format = "basic", string ImageBaseUrl = "")
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string PathFor(string outputRoot, Shop shop) => Path.Combine(outputRoot, $".{shop.Slug()}-sitemap-state.json");

    public static SitemapState? Load(string outputRoot, Shop shop) =>
        File.Exists(PathFor(outputRoot, shop)) ? JsonSerializer.Deserialize<SitemapState>(File.ReadAllText(PathFor(outputRoot, shop))) : null;

    public void Save(string outputRoot, Shop shop)
    {
        var path = PathFor(outputRoot, shop);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, Json));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public static void Delete(string outputRoot, Shop shop) => File.Delete(PathFor(outputRoot, shop));

    /// <summary>
    /// The shop's newest UpdatedAt. Read before the items, so anything that changes while a run is reading
    /// is newer than the watermark and gets picked up by the next update (at worst twice, which is harmless).
    /// </summary>
    public static async Task<DateTime> ReadWatermarkAsync(NpgsqlDataSource db, Shop shop)
    {
        await using var cmd = db.CreateCommand("SELECT max(i.updated_at) FROM item i JOIN seller s ON s.id = i.seller_id WHERE s.shop = @shop");
        cmd.Parameters.AddWithValue("shop", (short)shop);
        return await cmd.ExecuteScalarAsync() is DateTime d ? d : DateTime.MinValue;
    }

    public override string ToString() => Watermark.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " JST";
}
