using System.Diagnostics;
using Npgsql;
using ZenShop.Data.Queries;

namespace ZenShop.Seeder.Commands;

/// <summary>Reads every Listed item of a shop in keyset batches, the way a sitemap generator would, and prints the timing.</summary>
internal static class ReadListedCommand
{
    public static async Task RunAsync(Cli cli)
    {
        var (shop, _) = cli.RequireShop();
        var batchSize = cli.GetInt("batch-size") ?? 50_000;
        await using var db = NpgsqlDataSource.Create(cli.ConnectionString);

        var sw = Stopwatch.StartNew();
        var last = TimeSpan.Zero;
        long total = 0; var batches = 0; var slowest = TimeSpan.Zero;
        await foreach (var batch in ListedItemReader.ReadBatchesAsync(db, shop, batchSize))
        {
            var took = sw.Elapsed - last; last = sw.Elapsed;
            if (took > slowest) slowest = took;
            total += batch.Count; batches++;
            Console.Write($"\r  batch {batches,4}: {total,12:N0} rows  {sw.Elapsed.TotalSeconds,6:F2}s   ");
        }
        Console.WriteLine();
        Console.WriteLine($"{shop}: read {total:N0} Listed items in {batches} batches of {batchSize:N0} in {sw.Elapsed.TotalSeconds:F2}s " +
                          $"({total / Math.Max(sw.Elapsed.TotalSeconds, 0.001):N0} rows/s, slowest batch {slowest.TotalMilliseconds:N0} ms).");
    }
}
