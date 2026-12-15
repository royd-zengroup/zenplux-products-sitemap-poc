using System.Diagnostics;
using Npgsql;
using NpgsqlTypes;
using ZenShop.Data;
using ZenShop.Data.Entities;
using ZenShop.Seeder.Generation;

namespace ZenShop.Seeder.Commands;

/// <summary>
/// Makes a handful of random changes to a shop right now, as live traffic would: sales, delistings, price changes and
/// new listings, all stamped with the same moment. Meant for demonstrating incremental sitemap updates.
/// Unlike simulate-day, it does not move the simulated clock and is not deterministic.
/// </summary>
internal static class ChangesCommand
{
    public static async Task RunAsync(Cli cli)
    {
        var (shop, s) = cli.RequireShop();
        var seed = cli.SeedSettings();
        var count = cli.GetInt("count") ?? 20;
        if (count < 1) throw new ArgumentException("--count must be at least 1.");
        int sold = (int)Math.Round(count * 0.5), delisted = (int)Math.Round(count * 0.1), priced = (int)Math.Round(count * 0.25);
        var added = Math.Max(0, count - sold - delisted - priced);
        var sw = Stopwatch.StartNew();

        await using var conn = new NpgsqlConnection(cli.ConnectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var shopParam = ("shop", (object)(short)shop);

        var firstSeller = (int)await Db.ScalarAsync(conn, "SELECT coalesce(min(id), 0) FROM seller WHERE shop = @shop", shopParam);
        var sellerCount = (int)await Db.ScalarAsync(conn, "SELECT count(*) FROM seller WHERE shop = @shop", shopParam);
        if (sellerCount == 0) throw new InvalidOperationException($"{shop} has no data. Run: seed --shop {shop.Slug()}");

        // "Now" for these changes: the real JST time, but never earlier than the newest change already in the data
        // (simulate-day may have moved the shop's clock ahead), so every change is newer than the last sitemap build.
        DateTime latest;
        await using (var cmd = Db.Command(conn, "SELECT max(i.updated_at) FROM item i JOIN seller s ON s.id = i.seller_id WHERE s.shop = @shop", shopParam))
            latest = await cmd.ExecuteScalarAsync() is DateTime d ? d : DateTime.MinValue;
        var now = new DateTime(Math.Max(Jst.Now().Ticks, latest.AddSeconds(1).Ticks));
        now = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));

        // Random Listed items: a Bernoulli sample (uniform over the table), shuffled, then cut to size.
        var picks = await PickListedAsync(conn, shop, sold + delisted + priced);
        var soldItems = picks.Take(sold).ToList();
        var delistedItems = picks.Skip(sold).Take(delisted).ToList();
        var pricedItems = picks.Skip(sold + delisted).ToList();
        var rng = new Random();

        await CloseAsync(conn, soldItems, ItemStatus.Sold, now);
        await CloseAsync(conn, delistedItems, ItemStatus.Delisted, now);
        var newPrices = pricedItems.Select(i => Math.Max(0.50m, Math.Round(i.Price * (decimal)(0.8 + rng.NextDouble() * 0.4), 2))).ToArray();
        if (pricedItems.Count > 0)
            await Db.ExecAsync(conn, """
                UPDATE item i SET price = c.price, updated_at = @now
                FROM unnest(@ids, @prices) AS c(id, price) WHERE i.id = c.id
                """, ("ids", pricedItems.Select(i => i.Id).ToArray()), ("prices", newPrices), ("now", now));

        // New listings, listed at "now".
        long nextSku;
        await using (var cmd = Db.Command(conn, "SELECT next_sku_number FROM shop_state WHERE shop = @shop FOR UPDATE", shopParam))
            nextSku = await cmd.ExecuteScalarAsync() is long n ? n : throw new InvalidOperationException($"No shop_state row for {shop}. Re-run seed.");
        var gen = new ItemGenerator(shop, rng, new SellerPicker(firstSeller, sellerCount, seed.SellerSkew, new Random(s.RandomSeed)), seed.OddSkuRate);
        var newRows = new List<ItemRow>();
        var maxId = await Db.ScalarAsync(conn, "SELECT coalesce(max(id), 0) FROM item");
        BulkWriter.WriteItems(conn, added, seed.BatchSize, i => { var r = gen.NewListed(nextSku + i, now); newRows.Add(r); return r; }, _ => { });
        await ImageWriter.AddForAsync(conn, "i.id > @maxId", ("maxId", maxId));
        await Db.ExecAsync(conn, "UPDATE shop_state SET next_sku_number = @next WHERE shop = @shop", shopParam, ("next", nextSku + added));

        await tx.CommitAsync();

        var url = (int sellerId, string sku) => ProductUrl.Absolute(s.WebUrl, sellerId, sku);
        Console.WriteLine($"{shop}: {soldItems.Count + delistedItems.Count + pricedItems.Count + newRows.Count} changes at {Jst.Format(now)} in {sw.Elapsed.TotalSeconds:F1}s: " +
                          $"{soldItems.Count} sold, {delistedItems.Count} delisted, {pricedItems.Count} price changes, {newRows.Count} new listings");
        if (soldItems.Count > 0) Console.WriteLine($"  sold:         {url(soldItems[0].SellerId, soldItems[0].Sku)}");
        if (pricedItems.Count > 0) Console.WriteLine($"  price change: {url(pricedItems[0].SellerId, pricedItems[0].Sku)}  {pricedItems[0].Price:0.00} -> {newPrices[0]:0.00}");
        if (newRows.Count > 0) Console.WriteLine($"  new listing:  {url(newRows[0].SellerId, newRows[0].Sku)}");

        // Plain "kind url" lines, easy to read from a shell script.
        if (cli.Get("report") is { } reportPath)
            await File.WriteAllLinesAsync(reportPath,
                soldItems.Select(i => "sold " + url(i.SellerId, i.Sku))
                .Concat(delistedItems.Select(i => "delisted " + url(i.SellerId, i.Sku)))
                .Concat(pricedItems.Select(i => "price " + url(i.SellerId, i.Sku)))
                .Concat(newRows.Select(r => "new " + url(r.SellerId, r.Sku))));
    }

    private sealed record Pick(long Id, int SellerId, string Sku, decimal Price);

    private static async Task<List<Pick>> PickListedAsync(NpgsqlConnection conn, Shop shop, int n)
    {
        if (n == 0) return [];
        var rows = await Db.ScalarAsync(conn, "SELECT greatest(reltuples, 1)::bigint FROM pg_class WHERE relname = 'item'");
        var pct = Math.Min(100.0, n * 400.0 / rows); // ~4x what we need: most of the table is Listed, part of it is the other shop
        var picks = await QueryAsync($"FROM item i TABLESAMPLE BERNOULLI ({pct.ToString(System.Globalization.CultureInfo.InvariantCulture)})");
        return picks.Count >= n ? picks : await QueryAsync("FROM item i"); // tiny shop or unlucky sample

        async Task<List<Pick>> QueryAsync(string from)
        {
            await using var cmd = Db.Command(conn, $"""
                SELECT i.id, i.seller_id, i.sku, i.price {from} JOIN seller s ON s.id = i.seller_id
                WHERE i.status = {(short)ItemStatus.Listed} AND s.shop = @shop ORDER BY random() LIMIT @n
                """, ("shop", (short)shop), ("n", n));
            var list = new List<Pick>();
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) list.Add(new Pick(r.GetInt64(0), r.GetInt32(1), r.GetString(2), r.GetDecimal(3)));
            return list;
        }
    }

    private static Task<int> CloseAsync(NpgsqlConnection conn, List<Pick> items, ItemStatus status, DateTime now) =>
        items.Count == 0 ? Task.FromResult(0) : Db.ExecAsync(conn,
            $"UPDATE item SET status = {(short)status}, closed_at = @now, updated_at = @now WHERE id = ANY(@ids)",
            ("ids", items.Select(i => i.Id).ToArray()), ("now", now));
}
