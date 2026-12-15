using System.Runtime.CompilerServices;
using Npgsql;
using ZenShop.Data.Entities;

namespace ZenShop.Data.Queries;

/// <param name="UpdatedAt">JST wall clock (Kind Unspecified); see <see cref="Jst"/>.</param>
public readonly record struct ListedItem(long Id, int SellerId, string Sku, DateTime UpdatedAt);

/// <summary>
/// Streams every Listed item of one shop in keyset batches (WHERE id &gt; last ORDER BY id LIMIT n).
/// The shop flag lives on seller, so each batch joins seller; the (status, id) index drives the scan.
/// </summary>
public static class ListedItemReader
{
    private const string Sql = """
        SELECT i.id, i.seller_id, i.sku, i.updated_at
        FROM item i
        JOIN seller s ON s.id = i.seller_id
        WHERE i.status = @status AND s.shop = @shop AND i.id > @after
        ORDER BY i.id
        LIMIT @limit
        """;

    public static async IAsyncEnumerable<IReadOnlyList<ListedItem>> ReadBatchesAsync(
        NpgsqlDataSource db, Shop shop, int batchSize = 50_000,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        long after = 0;
        while (true)
        {
            var batch = new List<ListedItem>(batchSize);
            await using (var cmd = db.CreateCommand(Sql))
            {
                cmd.Parameters.AddWithValue("status", (short)ItemStatus.Listed);
                cmd.Parameters.AddWithValue("shop", (short)shop);
                cmd.Parameters.AddWithValue("after", after);
                cmd.Parameters.AddWithValue("limit", batchSize);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    batch.Add(new ListedItem(r.GetInt64(0), r.GetInt32(1), r.GetString(2), r.GetDateTime(3)));
            }

            if (batch.Count == 0) yield break;
            after = batch[^1].Id;
            yield return batch;
            if (batch.Count < batchSize) yield break;
        }
    }
}
