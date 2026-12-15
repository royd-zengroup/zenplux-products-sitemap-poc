using Npgsql;
using SimpleMvcSitemap;
using SimpleMvcSitemap.Routing;
using ZenShop.Data;
using ZenShop.Data.Queries;
using ZenShop.Sitemaps.Common;
using ZenShop.Sitemaps.SimpleMvcSitemap;

// Sitemap generation with SimpleMvcSitemap.Core (https://www.nuget.org/packages/SimpleMvcSitemap.Core), as a daily file job.
//
// What we learned about the library (v4.4.0), and how this tool deals with it:
// - It is built to serve sitemaps per request from MVC actions; its only output is an ActionResult.
//   We render those results into files through a stand-alone HttpContext (ActionResultFile).
// - Its paging helper (DynamicSitemapIndexProvider) pages an IQueryable with Skip/Take (OFFSET), per request.
//   Not used: we stream keyset batches from the database instead, one batch per file.
// - <loc> is written as given, only XML-escaped: we must pass URLs that are already percent-encoded.
//   --unescaped passes raw SKUs instead, to show what happens otherwise (verify then fails).
// - lastmod is written from DateTime.Kind: UTC → "...Z", Local → the process offset, Unspecified → no offset.
//   Our timestamps are JST wall clock and lastmod must be +09:00, so we pass Local and require a JST process.
// - priority and changefreq are left out unless set. No gzip, no incremental updates.

const string Tool = "SimpleMvcSitemap.Core";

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
                ZenShop.Sitemaps.SimpleMvcSitemap <command> --shop zenluxe|zenplus [options]

                Commands:
                  generate   Write the shop's product sitemaps and sitemap index, then publish them.
                  verify     Check the published sitemaps against the database (and the web app, if running).

                Options:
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
    var unescaped = ctx.Get("unescaped") is not null;
    SitemapTime.RequireJstProcess();
    Console.WriteLine($"{Tool}: generating {shop} sitemaps{(unescaped ? " (UNESCAPED URLs)" : "")} for {baseUrl}");

    var stats = new RunStats();
    var publisher = new SitemapPublisher(ctx.OutputRoot, shop);
    var provider = new SitemapProvider(new FixedBaseUrl(baseUrl));
    await using var db = NpgsqlDataSource.Create(ctx.ConnectionString);

    long urls = 0;
    var indexNodes = new List<SitemapIndexNode>();
    try
    {
        // One keyset batch = one sitemap file, so only one batch is in memory at a time.
        await foreach (var batch in ListedItemReader.ReadBatchesAsync(db, shop, SitemapPaths.MaxUrlsPerFile))
        {
            var nodes = batch.Select(i => new SitemapNode(unescaped
                    ? $"{baseUrl}{ProductUrl.PathPrefix}{i.SellerId}:{i.Sku}"
                    : ProductUrl.Absolute(baseUrl, i.SellerId, i.Sku))
                { LastModificationDate = SitemapTime.ForLibrary(i.UpdatedAt) }).ToList();

            var name = $"sitemap-{indexNodes.Count + 1}.xml";
            await ActionResultFile.WriteAsync(provider.CreateSitemap(new SitemapModel(nodes)), Path.Combine(publisher.StagingFolder, name));
            indexNodes.Add(new SitemapIndexNode(SitemapPaths.PublicUrl(baseUrl, name)) { LastModificationDate = SitemapTime.ForLibrary(batch.Max(i => i.UpdatedAt)) });
            urls += batch.Count;
            Console.Write($"\r  {indexNodes.Count} files, {urls:N0} URLs, {stats.Elapsed.TotalSeconds:F1}s   ");
        }
        Console.WriteLine();

        await ActionResultFile.WriteAsync(provider.CreateSitemapIndex(new SitemapIndexModel(indexNodes)),
            Path.Combine(publisher.StagingFolder, SitemapPaths.IndexFileName));
        publisher.Publish();
    }
    catch
    {
        publisher.Abandon();
        throw;
    }

    stats.Print(Tool, publisher.FinalFolder, urls);
}

/// <summary>Resolves relative URLs against the shop's public base URL instead of the (absent) request host.</summary>
internal sealed class FixedBaseUrl(string baseUrl) : IBaseUrlProvider
{
    public Uri BaseUrl { get; } = new(baseUrl);
}
