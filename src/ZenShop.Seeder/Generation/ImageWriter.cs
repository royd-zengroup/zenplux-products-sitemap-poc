using Npgsql;
using ZenShop.Seeder.Commands;

namespace ZenShop.Seeder.Generation;

/// <summary>
/// Gives items their photos in item_image: 1 to 6 per item (3.5 on average), position 0 being the main image.
/// Done in SQL from the item ids (deterministic), right after the items are inserted.
/// Path: <c>{sellerId}/1-{7-digit number}/{uuid}</c>; the sized file is <c>{path}-large.jpg</c>.
/// </summary>
public static class ImageWriter
{
    /// <summary>Adds images to the items matched by <paramref name="itemFilter"/> (SQL on alias i).</summary>
    public static Task<int> AddForAsync(NpgsqlConnection conn, string itemFilter, params (string Name, object Value)[] ps) =>
        Db.ExecAsync(conn, $"""
            INSERT INTO item_image (item_id, position, path)
            SELECT i.id, g.p, i.seller_id || '/1-' || lpad((i.id % 10000000)::text, 7, '0') || '/' ||
                   substr(h, 1, 8) || '-' || substr(h, 9, 4) || '-' || substr(h, 13, 4) || '-' || substr(h, 17, 4) || '-' || substr(h, 21, 12)
            FROM item i
            CROSS JOIN LATERAL generate_series(0, ((i.id * 2654435761) % 6)::int) AS g(p)
            CROSS JOIN LATERAL md5(i.id || ':' || g.p) AS h
            WHERE {itemFilter}
            """, ps);
}
