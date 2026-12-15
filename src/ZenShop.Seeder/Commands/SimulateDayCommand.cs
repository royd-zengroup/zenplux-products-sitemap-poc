using System.Diagnostics;
using Npgsql;
using ZenShop.Data;
using ZenShop.Data.Entities;
using ZenShop.Seeder.Generation;

namespace ZenShop.Seeder.Commands;

/// <summary>
/// Moves the shop's simulated clock forward one day at a time (JST midnight to JST midnight after a default seed).
/// Every change made for a day gets an UpdatedAt inside that day, (previous now, new now], so incremental sitemap
/// regeneration can pick it up. All timestamps are JST wall clock.
/// </summary>
internal static class SimulateDayCommand
{
    private const string ShopListed = "s.id = i.seller_id AND s.shop = @shop AND i.status = 1";

    // Deterministic time of day for a row, so repeated runs give the same data.
    private const string TimeInDay = "@prev + (((i.id * 2654435761 + @day * 7919) % 86400000) * interval '1 millisecond')";

    public static async Task RunAsync(Cli cli)
    {
        var (shop, s) = cli.RequireShop();
        var seed = cli.SeedSettings();
        var sim = cli.SimulateSettings();
        var days = cli.GetInt("days") ?? 1;

        await using var conn = new NpgsqlConnection(cli.ConnectionString);
        await conn.OpenAsync();

        var firstSeller = (int)await Db.ScalarAsync(conn, "SELECT coalesce(min(id), 0) FROM seller WHERE shop = @shop", ("shop", (short)shop));
        var sellerCount = (int)await Db.ScalarAsync(conn, "SELECT count(*) FROM seller WHERE shop = @shop", ("shop", (short)shop));
        if (sellerCount == 0) throw new InvalidOperationException($"{shop} has no data. Run: seed --shop {shop.ToString().ToLowerInvariant()}");

        long tAdded = 0, tSold = 0, tExpired = 0, tDelisted = 0, tUpdated = 0;
        for (var d = 0; d < days; d++)
        {
            var sw = Stopwatch.StartNew();
            await using var tx = await conn.BeginTransactionAsync();

            DateTime prev; long nextSku; int dayNo;
            await using (var cmd = Db.Command(conn, "SELECT simulated_now, next_sku_number, simulated_days FROM shop_state WHERE shop = @shop FOR UPDATE", ("shop", (short)shop)))
            await using (var r = await cmd.ExecuteReaderAsync())
            {
                if (!await r.ReadAsync()) throw new InvalidOperationException($"No shop_state row for {shop}. Re-run seed.");
                prev = r.GetDateTime(0); nextSku = r.GetInt64(1); dayNo = r.GetInt32(2) + 1;
            }
            var now = prev.AddDays(1);
            var daySeed = s.RandomSeed * 10_007 + dayNo * 101; // spaced so the per-step seeds (+1..+3) never repeat across days
            (string, object)[] p = [("shop", (short)shop), ("prev", prev), ("now", now), ("day", dayNo)];

            var listedAtStart = await Db.ScalarAsync(conn, $"SELECT count(*) FROM item i JOIN seller s ON {ShopListed}", p);

            // 1. Expire listed items older than ExpireAfterDays. Closed at their 14-day mark, but never before this day starts.
            var expired = await Db.ExecAsync(conn, $"""
                UPDATE item i SET status = {(short)ItemStatus.Expired},
                    closed_at  = GREATEST(i.listed_at + make_interval(days => @expire), @prev + interval '1 second'),
                    updated_at = GREATEST(i.listed_at + make_interval(days => @expire), @prev + interval '1 second')
                FROM seller s
                WHERE {ShopListed} AND i.listed_at <= @now - make_interval(days => @expire)
                """, [.. p, ("expire", seed.ExpireAfterDays)]);

            // 2-4. Sell, delist, change prices on random samples of the remaining listed items.
            var sold = await SampleUpdateAsync(conn, p, sim.SellRate, daySeed + 1,
                $"status = {(short)ItemStatus.Sold}, closed_at = {TimeInDay}, updated_at = {TimeInDay}");
            var delisted = await SampleUpdateAsync(conn, p, sim.DelistRate, daySeed + 2,
                $"status = {(short)ItemStatus.Delisted}, closed_at = {TimeInDay}, updated_at = {TimeInDay}");
            var updated = await SampleUpdateAsync(conn, p, sim.PriceChangeRate, daySeed + 3,
                $"price = GREATEST(0.50, round(i.price * (0.80 + ((i.id * 40503 + @day) % 41) / 100.0), 2)), updated_at = {TimeInDay}");

            // 5. New listings spread over the day, in time order.
            var toAdd = (long)Math.Round(listedAtStart * sim.NewItemRate);
            var rng = new Random(daySeed);
            var gen = new ItemGenerator(shop, rng, new SellerPicker(firstSeller, sellerCount, seed.SellerSkew, new Random(s.RandomSeed)), seed.OddSkuRate);
            var maxId = await Db.ScalarAsync(conn, "SELECT coalesce(max(id), 0) FROM item");
            BulkWriter.WriteItems(conn, toAdd, seed.BatchSize,
                i => gen.NewListed(nextSku + i, prev + TimeSpan.FromDays((i + rng.NextDouble()) / toAdd)), _ => { });
            await ImageWriter.AddForAsync(conn, "i.id > @maxId", ("maxId", maxId));

            await Db.ExecAsync(conn, """
                UPDATE shop_state SET simulated_now = @now, next_sku_number = @next, simulated_days = @day WHERE shop = @shop
                """, [.. p, ("next", nextSku + toAdd)]);
            await tx.CommitAsync();

            Console.WriteLine($"{shop} day {dayNo} ({Jst.Format(prev)} -> {Jst.Format(now)}): " +
                              $"added {toAdd:N0}, sold {sold:N0}, expired {expired:N0}, delisted {delisted:N0}, price changes {updated:N0}  [{sw.Elapsed.TotalSeconds:F1}s]");
            tAdded += toAdd; tSold += sold; tExpired += expired; tDelisted += delisted; tUpdated += updated;
        }

        if (days > 1)
            Console.WriteLine($"Total over {days} days: added {tAdded:N0}, sold {tSold:N0}, expired {tExpired:N0}, delisted {tDelisted:N0}, price changes {tUpdated:N0}");
        await Db.ExecAsync(conn, "ANALYZE item;");
        Db.PrintCounts(shop, await Db.CountsByStatusAsync(conn, shop));
    }

    /// <summary>Updates a deterministic random sample (TABLESAMPLE ... REPEATABLE) of the shop's listed items.</summary>
    private static Task<int> SampleUpdateAsync(NpgsqlConnection conn, (string, object)[] p, double rate, int seed, string set) =>
        rate <= 0 ? Task.FromResult(0) : Db.ExecAsync(conn, $"""
            UPDATE item i SET {set}
            FROM (SELECT id FROM item TABLESAMPLE BERNOULLI (@pct) REPEATABLE (@seed)) smp, seller s
            WHERE i.id = smp.id AND {ShopListed}
            """, [.. p, ("pct", Math.Min(100, rate * 100)), ("seed", (double)seed)]);
}
