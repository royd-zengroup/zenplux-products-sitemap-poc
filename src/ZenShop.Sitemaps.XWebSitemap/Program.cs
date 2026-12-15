using Npgsql;
using X.Web.Sitemap;
using X.Web.Sitemap.Extensions;
using X.Web.Sitemap.Generators;
using ZenShop.Data;
using ZenShop.Data.Entities;
using ZenShop.Data.Queries;
using ZenShop.Sitemaps.Common;

// Sitemap generation with X.Web.Sitemap (https://github.com/a-gubskiy/X.Web.Sitemap).
//
// What we learned about the library (v3.0.0), and how this tool deals with it:
// - <loc> is written as given, only XML-escaped: we must pass URLs that are already percent-encoded.
//   --unescaped passes raw SKUs instead, to show what happens otherwise (verify then fails).
// - Url.Priority is a non-nullable double defaulting to 0.0 and is always written: we set the protocol default 0.5.
// - SitemapGenerator splits at 5,000 URLs by default and holds every URL in memory (~2 GB for 3M): not used,
//   we cut files ourselves and serialize each with Sitemap.ToXml().
// - No gzip and no incremental updates. We gzip the library's XML ourselves, and the daily layout keeps
//   file membership stable so that most files come out byte-identical from one day to the next.
// - lastmod: a UTC DateTime is written as +00:00; any other DateTime with the offset of the process time zone.
//   An explicit offset is impossible (setting Url.LastMod is parsed back to a local DateTime). Our timestamps are
//   JST wall clock and lastmod must be +09:00, so the job refuses to run unless the process time zone is JST.

const string Tool = "X.Web.Sitemap";
const double Priority = 0.5;

try
{
    var ctx = new ToolContext(args);
    switch (ctx.Command)
    {
        case "generate":
            await GenerateAsync(ctx);
            return 0;
        case "verify":
            Console.WriteLine($"Verifying {ctx.Shop} sitemaps in {SitemapPaths.ShopFolder(ctx.OutputRoot, ctx.Shop)}");
            var report = await SitemapValidator.ValidateAsync(ctx.ConnectionString, ctx.Shop,
                SitemapPaths.ShopFolder(ctx.OutputRoot, ctx.Shop), ctx.BaseUrl, ctx.WebUrl, ctx.GetInt("http-samples") ?? 20, SitemapTime.LastmodOffset);
            SitemapValidator.Print(report);
            return report.Ok ? 0 : 1;
        default:
            Console.WriteLine("""
                ZenShop.Sitemaps.XWebSitemap <command> --shop zenluxe|zenplus [options]

                Commands:
                  generate   Write the shop's product sitemaps and sitemap index, then publish them.
                  verify     Check the published sitemaps against the database (and the web app, if running).

                Options:
                  --layout daily|id         daily (default): files per JST listing day (parts of up to 50k), stable membership.
                                            id: consecutive 50k chunks of Listed items in Id order (baseline).
                  --no-gzip                 Write .xml instead of .xml.gz.
                  --unescaped               Put raw SKUs in <loc>, without percent-encoding (to test the library's escaping).
                  --base-url URL            Public base URL for <loc> (default: Shops:<shop>:BaseUrl).
                  --output DIR              Sitemap root folder (default: src/ZenShop.Web/wwwroot/sitemaps).
                  --web-url URL             verify: where ZenShop.Web serves the shop (default: Shops:<shop>:WebUrl).
                  --http-samples N          verify: product URLs to request (default 20; 0 to skip HTTP checks).
                  --connection CS           Npgsql connection string.
                """);
            return ctx.Command == "help" ? 0 : 2;
    }
}
catch (Exception e) when (e is ArgumentException or InvalidOperationException or NpgsqlException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 1;
}

static async Task GenerateAsync(ToolContext ctx)
{
    SitemapTime.RequireJstProcess();
    var shop = ctx.Shop;
    var baseUrl = ctx.BaseUrl.TrimEnd('/');
    var layout = ctx.Get("layout") ?? "daily";
    var gzip = ctx.Get("no-gzip") is null;
    var unescaped = ctx.Get("unescaped") is not null;
    Console.WriteLine($"{Tool}: generating {shop} sitemaps ({layout} layout, {(gzip ? "gzip" : "uncompressed")}{(unescaped ? ", UNESCAPED URLs" : "")}) for {baseUrl}");

    var stats = new RunStats();
    var publisher = new SitemapPublisher(ctx.OutputRoot, shop);
    await using var db = NpgsqlDataSource.Create(ctx.ConnectionString);

    Url ToUrl(int sellerId, string sku, DateTime updatedAt) => new()
    {
        Location = unescaped ? $"{baseUrl}{ProductUrl.PathPrefix}{sellerId}:{sku}" : ProductUrl.Absolute(baseUrl, sellerId, sku),
        TimeStamp = SitemapTime.ForLibrary(updatedAt), // JST wall clock → written as +09:00
        Priority = Priority,
    };

    long urls = 0;
    var sitemaps = new List<SitemapInfo>();
    async Task WriteSitemapAsync(string baseName, IReadOnlyCollection<Url> nodes, DateTime lastChangeJst)
    {
        var name = SitemapFile.Name(baseName, gzip);
        await SitemapFile.WriteAsync(new Sitemap(nodes).ToXml(), Path.Combine(publisher.StagingFolder, name));
        sitemaps.Add(new SitemapInfo(new Uri(SitemapPaths.PublicUrl(baseUrl, name)), SitemapTime.ForLibrary(lastChangeJst)));
        urls += nodes.Count;
        Console.Write($"\r  {sitemaps.Count} files, {urls:N0} URLs, {stats.Elapsed.TotalSeconds:F1}s   ");
    }

    try
    {
        if (layout == "daily")
        {
            // One group per JST listing day, split into parts of up to 50,000 items. Parts are cut by position among
            // ALL the day's items (closed ones included, which are never deleted), so an item never moves to another
            // file. New listings only ever land in the newest day's files.
            // The file's lastmod is the newest UpdatedAt of any of its items: selling, expiring, delisting and price
            // changes all set UpdatedAt, so it moves exactly when the file's content changes.
            foreach (var day in await ListingDayReader.DaysWithListedItemsAsync(db, shop))
            {
                var items = await ListingDayReader.ReadDayAsync(db, shop, day);
                for (var part = 0; part * SitemapPaths.MaxUrlsPerFile < items.Count; part++)
                {
                    var slice = items.Skip(part * SitemapPaths.MaxUrlsPerFile).Take(SitemapPaths.MaxUrlsPerFile).ToList();
                    var listed = slice.Where(i => i.Status == ItemStatus.Listed).Select(i => ToUrl(i.SellerId, i.Sku, i.UpdatedAt)).ToList();
                    if (listed.Count == 0) continue; // everything in this part has closed: no file
                    await WriteSitemapAsync($"sitemap-{day:yyyy-MM-dd}-{part + 1}", listed, slice.Max(i => i.UpdatedAt));
                }
            }
        }
        else if (layout == "id")
        {
            // Baseline: consecutive chunks of 50,000 Listed items in Id order. Closing items shifts every later chunk.
            await foreach (var batch in ListedItemReader.ReadBatchesAsync(db, shop, SitemapPaths.MaxUrlsPerFile))
                await WriteSitemapAsync($"sitemap-{sitemaps.Count + 1}", batch.Select(i => ToUrl(i.SellerId, i.Sku, i.UpdatedAt)).ToList(),
                                        batch.Max(i => i.UpdatedAt));
        }
        else throw new ArgumentException($"Unknown --layout '{layout}'. Use daily or id.");
        Console.WriteLine();

        new SitemapIndexGenerator().GenerateSitemapIndex(sitemaps, publisher.StagingFolder, SitemapPaths.IndexFileName);
        publisher.CompareWithLive().Print();
        publisher.Publish();
    }
    catch
    {
        publisher.Abandon();
        throw;
    }

    stats.Print(Tool, publisher.FinalFolder, urls);
}
