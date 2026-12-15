using Npgsql;
using ZenShop.Data.Entities;

namespace ZenShop.Data.Queries;

/// <param name="UpdatedAt">JST wall clock (Kind Unspecified); see <see cref="Jst"/>.</param>
/// <param name="Title">Only read with details, and only for Listed items; otherwise null.</param>
/// <param name="ImagePath">Main image (<see cref="Entities.ItemImage"/> position 0), as <see cref="Title"/>.</param>
public readonly record struct DayItem(long Id, int SellerId, string Sku, ItemStatus Status, DateTime UpdatedAt,
                                      string? Title = null, string? ImagePath = null);

/// <summary>
/// Reads a shop's items by listing day (JST), for date-partitioned sitemaps.
/// A day's items are returned with every status: closed items are never deleted, so an item's position within its
/// listing day never changes, which keeps sitemap file membership stable from one run to the next.
/// </summary>
public static class ListingDayReader
{
    /// <summary>JST listing days (00:00, Kind Unspecified) that still have at least one Listed item, oldest first.</summary>
    public static async Task<List<DateTime>> DaysWithListedItemsAsync(NpgsqlDataSource db, Shop shop, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT DISTINCT date_trunc('day', i.listed_at)
            FROM item i JOIN seller s ON s.id = i.seller_id
            WHERE i.status = @listed AND s.shop = @shop
            ORDER BY 1
            """);
        cmd.Parameters.AddWithValue("listed", (short)ItemStatus.Listed);
        cmd.Parameters.AddWithValue("shop", (short)shop);
        var days = new List<DateTime>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) days.Add(r.GetDateTime(0));
        return days;
    }

    /// <summary>
    /// All of the shop's items listed on <paramref name="day"/> (JST), any status, in Id order.
    /// With <paramref name="details"/>, Listed items also get their title and main image path.
    /// </summary>
    /// <remarks>
    /// Main images are read in a second query, by the day's item id range on item_image's primary key. A plain
    /// LEFT JOIN made PostgreSQL scan the whole image table (15M rows) for every day: 0.9 s per day against 0.2 s.
    /// Ids follow listing time, so one day's items form a narrow id range.
    /// </remarks>
    public static async Task<List<DayItem>> ReadDayAsync(NpgsqlDataSource db, Shop shop, DateTime day, CancellationToken ct = default,
                                                         bool details = false)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT i.id, i.seller_id, i.sku, i.status, i.updated_at, {(details ? "CASE WHEN i.status = 1 THEN i.title END" : "NULL::text")}
            FROM item i JOIN seller s ON s.id = i.seller_id
            WHERE s.shop = @shop AND i.listed_at >= @from AND i.listed_at < @to
            ORDER BY i.id
            """);
        cmd.Parameters.AddWithValue("shop", (short)shop);
        cmd.Parameters.AddWithValue("from", day.Date);
        cmd.Parameters.AddWithValue("to", day.Date.AddDays(1));
        var items = new List<DayItem>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                items.Add(new DayItem(r.GetInt64(0), r.GetInt32(1), r.GetString(2), (ItemStatus)r.GetInt16(3), r.GetDateTime(4),
                                      r.IsDBNull(5) ? null : r.GetString(5)));
        if (!details) return items;

        var listed = items.Where(i => i.Status == ItemStatus.Listed).ToList();
        if (listed.Count == 0) return items;
        var images = new Dictionary<long, string>(listed.Count);
        await using (var img = db.CreateCommand("SELECT item_id, path FROM item_image WHERE item_id BETWEEN @first AND @last AND position = 0"))
        {
            img.Parameters.AddWithValue("first", listed[0].Id);
            img.Parameters.AddWithValue("last", listed[^1].Id);
            await using var r = await img.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) images[r.GetInt64(0)] = r.GetString(1);
        }
        for (var k = 0; k < items.Count; k++)
            if (items[k].Status == ItemStatus.Listed && images.TryGetValue(items[k].Id, out var path))
                items[k] = items[k] with { ImagePath = path };
        return items;
    }
}
