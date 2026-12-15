using Npgsql;
using X.Web.Sitemap;
using X.Web.Sitemap.Extensions;
using X.Web.Sitemap.Generators;
using ZenShop.Data;
using ZenShop.Data.Queries;
using ZenShop.Sitemaps.Common;

// Sitemap generation with X.Web.Sitemap (https://github.com/a-gubskiy/X.Web.Sitemap).
//
// What we learned about the library (v3.0.0), and how this tool deals with it:
// - <loc> is written as given, only XML-escaped: we must pass URLs that are already percent-encoded.
//   --unescaped passes raw SKUs instead, to show what happens otherwise (verify then fails).
// - Url.Priority is a non-nullable double defaulting to 0.0 and is always written: we set the protocol default 0.5.
// - SitemapGenerator splits at 5,000 URLs by default: we raise it to the protocol maximum of 50,000.
// - No gzip and no incremental updates: every run regenerates everything.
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
                  --mode batched|generator  batched (default): one Sitemap per 50k keyset batch, streamed from the database.
                                            generator: the library's SitemapGenerator over all URLs at once.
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
    var shop = ctx.Shop;
    var baseUrl = ctx.BaseUrl.TrimEnd('/');
    var mode = ctx.Get("mode") ?? "batched";
    var unescaped = ctx.Get("unescaped") is not null;
    SitemapTime.RequireJstProcess();
    Console.WriteLine($"{Tool}: generating {shop} sitemaps ({mode} mode{(unescaped ? ", UNESCAPED URLs" : "")}) for {baseUrl}");

    var stats = new RunStats();
    var publisher = new SitemapPublisher(ctx.OutputRoot, shop);
    await using var db = NpgsqlDataSource.Create(ctx.ConnectionString);

    Url ToUrl(ListedItem i) => new()
    {
        Location = unescaped ? $"{baseUrl}{ProductUrl.PathPrefix}{i.SellerId}:{i.Sku}" : ProductUrl.Absolute(baseUrl, i.SellerId, i.Sku),
        TimeStamp = SitemapTime.ForLibrary(i.UpdatedAt), // JST wall clock → written as +09:00
        Priority = Priority,
    };

    long urls = 0;
    var sitemaps = new List<SitemapInfo>();
    try
    {
        if (mode == "batched")
        {
            // One keyset batch = one sitemap file, so only one batch is in memory at a time.
            await foreach (var batch in ListedItemReader.ReadBatchesAsync(db, shop, SitemapPaths.MaxUrlsPerFile))
            {
                var name = $"sitemap-{sitemaps.Count + 1}.xml";
                await new Sitemap(batch.Select(ToUrl)).SaveAsync(Path.Combine(publisher.StagingFolder, name));
                sitemaps.Add(new SitemapInfo(new Uri(SitemapPaths.PublicUrl(baseUrl, name)), SitemapTime.ForLibrary(batch.Max(i => i.UpdatedAt))));
                urls += batch.Count;
                Console.Write($"\r  {sitemaps.Count} files, {urls:N0} URLs, {stats.Elapsed.TotalSeconds:F1}s   ");
            }
            Console.WriteLine();
        }
        else if (mode == "generator")
        {
            // The library's own splitter, fed lazily from the database.
            var all = ListedItemReader.ReadBatchesAsync(db, shop).ToBlockingEnumerable()
                .SelectMany(b => b).Select(i => { urls++; return ToUrl(i); });
            var generator = new SitemapGenerator { MaxNumberOfUrlsPerSitemap = SitemapPaths.MaxUrlsPerFile };
            var files = generator.GenerateSitemaps(all, publisher.StagingFolder, "sitemap");
            var now = SitemapTime.ForLibrary(Jst.Now());
            sitemaps.AddRange(files.Select(f => new SitemapInfo(new Uri(SitemapPaths.PublicUrl(baseUrl, f.Name)), now)));
        }
        else throw new ArgumentException($"Unknown --mode '{mode}'. Use batched or generator.");

        new SitemapIndexGenerator().GenerateSitemapIndex(sitemaps, publisher.StagingFolder, SitemapPaths.IndexFileName);
        publisher.Publish();
    }
    catch
    {
        publisher.Abandon();
        throw;
    }

    stats.Print(Tool, publisher.FinalFolder, urls);
}
