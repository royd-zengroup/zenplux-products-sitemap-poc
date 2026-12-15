using System.Diagnostics;
using Npgsql;
using ZenShop.Data;
using ZenShop.Data.Entities;
using ZenShop.Seeder.Generation;

namespace ZenShop.Seeder.Commands;

internal static class SeedCommand
{
    public static async Task RunAsync(Cli cli)
    {
        var (shop, s) = cli.RequireShop();
        var seed = cli.SeedSettings();
        // JST wall clock. --now without an offset is taken as JST; default is today 00:00 JST.
        var now = seed.Now is { } n ? Jst.Parse(n) : Jst.Today();

        Console.WriteLine($"Seeding {shop}: {s.Items:N0} items, {s.Sellers:N0} sellers (IDs {s.FirstSellerId}..{s.FirstSellerId + s.Sellers - 1}), " +
                          $"random seed {s.RandomSeed}, odd SKU rate {seed.OddSkuRate:P1}, now {Jst.Format(now)}");
        var total = Stopwatch.StartNew();

        await MigrateCommand.RunAsync(cli.ConnectionString);
        await using var conn = new NpgsqlConnection(cli.ConnectionString);
        await conn.OpenAsync();

        await ClearShopAsync(conn, shop);

        var rng = new Random(s.RandomSeed);
        BulkWriter.WriteSellers(conn, shop, s.FirstSellerId, s.Sellers);

        var picker = new SellerPicker(s.FirstSellerId, s.Sellers, seed.SellerSkew, rng);
        var gen = new ItemGenerator(shop, rng, picker, seed.OddSkuRate);
        var planner = new SeedItemPlanner(seed, now, s.Items);

        var load = Stopwatch.StartNew();
        BulkWriter.WriteItems(conn, s.Items, seed.BatchSize, i => planner.Plan(gen, i, rng), written =>
        {
            var rate = written / Math.Max(load.Elapsed.TotalSeconds, 0.001);
            Console.Write($"\r  inserted {written,12:N0} / {s.Items:N0} ({100.0 * written / s.Items,5:F1}%)  {load.Elapsed.TotalSeconds,6:F1}s  {rate,9:N0} rows/s   ");
        });
        Console.WriteLine();

        var images = Stopwatch.StartNew();
        Console.Write("  adding item images...");
        var imageCount = await ImageWriter.AddForAsync(conn, "i.seller_id IN (SELECT id FROM seller WHERE shop = @shop)", ("shop", (short)shop));
        Console.WriteLine($" {imageCount:N0} in {images.Elapsed.TotalSeconds:F1}s");

        Console.WriteLine("  analyzing...");
        await Db.ExecAsync(conn, "ANALYZE seller; ANALYZE item; ANALYZE item_image;");

        await Db.ExecAsync(conn, """
            INSERT INTO shop_state (shop, simulated_now, next_sku_number, simulated_days)
            VALUES (@shop, @now, @next, 0)
            """, ("shop", (short)shop), ("now", now), ("next", (long)s.Items));

        Console.WriteLine($"Done in {total.Elapsed.TotalSeconds:F1}s ({gen.OddSkus:N0} odd SKUs).");
        Db.PrintCounts(shop, await Db.CountsByStatusAsync(conn, shop));
    }

    /// <summary>Removes the shop's existing data. TRUNCATE when the other shop is empty (fast), DELETE otherwise.</summary>
    private static async Task ClearShopAsync(NpgsqlConnection conn, Shop shop)
    {
        var others = await Db.ScalarAsync(conn, "SELECT count(*) FROM seller WHERE shop <> @shop", ("shop", (short)shop));
        var sw = Stopwatch.StartNew();
        if (others == 0)
        {
            await Db.ExecAsync(conn, "TRUNCATE item, item_image, seller, shop_state RESTART IDENTITY");
        }
        else
        {
            Console.WriteLine($"  removing existing {shop} data (the other shop's data is kept)...");
            await Db.ExecAsync(conn, "DELETE FROM item_image im USING item i, seller s WHERE i.id = im.item_id AND s.id = i.seller_id AND s.shop = @shop", ("shop", (short)shop));
            await Db.ExecAsync(conn, "DELETE FROM item i USING seller s WHERE s.id = i.seller_id AND s.shop = @shop", ("shop", (short)shop));
            await Db.ExecAsync(conn, "DELETE FROM seller WHERE shop = @shop", ("shop", (short)shop));
            await Db.ExecAsync(conn, "DELETE FROM shop_state WHERE shop = @shop", ("shop", (short)shop));
        }
        if (sw.Elapsed.TotalSeconds > 1) Console.WriteLine($"  cleared in {sw.Elapsed.TotalSeconds:F1}s");
    }
}
