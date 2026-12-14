using Npgsql;
using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Commands;

internal static class Db
{
    public static async Task<long> ScalarAsync(NpgsqlConnection conn, string sql, params (string Name, object Value)[] ps)
    {
        await using var cmd = Command(conn, sql, ps);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    public static async Task<int> ExecAsync(NpgsqlConnection conn, string sql, params (string Name, object Value)[] ps)
    {
        await using var cmd = Command(conn, sql, ps);
        cmd.CommandTimeout = 0;
        return await cmd.ExecuteNonQueryAsync();
    }

    public static NpgsqlCommand Command(NpgsqlConnection conn, string sql, params (string Name, object Value)[] ps)
    {
        var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 0 };
        foreach (var (name, value) in ps) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }

    public static async Task<SortedDictionary<ItemStatus, long>> CountsByStatusAsync(NpgsqlConnection conn, Shop shop)
    {
        var result = new SortedDictionary<ItemStatus, long>();
        foreach (var st in Enum.GetValues<ItemStatus>()) result[st] = 0;
        await using var cmd = Command(conn, """
            SELECT i.status, count(*) FROM item i JOIN seller s ON s.id = i.seller_id
            WHERE s.shop = @shop GROUP BY i.status
            """, ("shop", (short)shop));
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result[(ItemStatus)r.GetInt16(0)] = r.GetInt64(1);
        return result;
    }

    public static void PrintCounts(Shop shop, SortedDictionary<ItemStatus, long> counts)
    {
        var total = counts.Values.Sum();
        Console.WriteLine($"{shop}: {total:N0} items");
        foreach (var (status, n) in counts)
            Console.WriteLine($"  {status,-9} {n,12:N0}  {(total == 0 ? 0 : 100.0 * n / total),5:F1}%");
    }
}
