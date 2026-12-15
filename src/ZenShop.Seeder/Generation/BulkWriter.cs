using Npgsql;
using NpgsqlTypes;
using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Generation;

/// <summary>Writes rows with PostgreSQL binary COPY, one COPY per batch.</summary>
public static class BulkWriter
{
    private const string ItemCopy =
        "COPY item (seller_id, sku, title, price, status, listed_at, updated_at, closed_at) FROM STDIN (FORMAT BINARY)";

    /// <summary>Writes up to <paramref name="count"/> rows produced by <paramref name="next"/>, calling onBatch after each batch.</summary>
    public static void WriteItems(NpgsqlConnection conn, long count, int batchSize, Func<long, ItemRow> next, Action<long> onBatch)
    {
        long written = 0;
        while (written < count)
        {
            var end = Math.Min(count, written + batchSize);
            using (var imp = conn.BeginBinaryImport(ItemCopy))
            {
                for (; written < end; written++)
                {
                    var r = next(written);
                    imp.StartRow();
                    imp.Write(r.SellerId, NpgsqlDbType.Integer);
                    imp.Write(r.Sku, NpgsqlDbType.Varchar);
                    imp.Write(r.Title, NpgsqlDbType.Varchar);
                    imp.Write(r.Price, NpgsqlDbType.Numeric);
                    imp.Write((short)r.Status, NpgsqlDbType.Smallint);
                    // JST wall clock in timestamp without time zone columns.
                    imp.Write(r.ListedAt, NpgsqlDbType.Timestamp);
                    imp.Write(r.UpdatedAt, NpgsqlDbType.Timestamp);
                    if (r.ClosedAt is { } c) imp.Write(c, NpgsqlDbType.Timestamp); else imp.WriteNull();
                }
                imp.Complete();
            }
            onBatch(written);
        }
    }

    public static void WriteSellers(NpgsqlConnection conn, Shop shop, int firstId, int count)
    {
        using var imp = conn.BeginBinaryImport("COPY seller (id, name, shop) FROM STDIN (FORMAT BINARY)");
        for (var id = firstId; id < firstId + count; id++)
        {
            imp.StartRow();
            imp.Write(id, NpgsqlDbType.Integer);
            imp.Write($"Seller {id}", NpgsqlDbType.Varchar);
            imp.Write((short)shop, NpgsqlDbType.Smallint);
        }
        imp.Complete();
    }
}
