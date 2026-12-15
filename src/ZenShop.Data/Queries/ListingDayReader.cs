using Npgsql;
using ZenShop.Data.Entities;

namespace ZenShop.Data.Queries;

/// <param name="UpdatedAt">JST wall clock (Kind Unspecified); see <see cref="Jst"/>.</param>
public readonly record struct DayItem(long Id, int SellerId, string Sku, ItemStatus Status, DateTime UpdatedAt);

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

    /// <summary>All of the shop's items listed on <paramref name="day"/> (JST), any status, in Id order.</summary>
    public static async Task<List<DayItem>> ReadDayAsync(NpgsqlDataSource db, Shop shop, DateTime day, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT i.id, i.seller_id, i.sku, i.status, i.updated_at
            FROM item i JOIN seller s ON s.id = i.seller_id
            WHERE s.shop = @shop AND i.listed_at >= @from AND i.listed_at < @to
            ORDER BY i.id
            """);
        cmd.Parameters.AddWithValue("shop", (short)shop);
        cmd.Parameters.AddWithValue("from", day.Date);
        cmd.Parameters.AddWithValue("to", day.Date.AddDays(1));
        var items = new List<DayItem>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            items.Add(new DayItem(r.GetInt64(0), r.GetInt32(1), r.GetString(2), (ItemStatus)r.GetInt16(3), r.GetDateTime(4)));
        return items;
    }
}
