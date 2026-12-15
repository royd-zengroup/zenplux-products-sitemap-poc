using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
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
// - No gzip and no incremental updates. We gzip the library's XML ourselves. The daily layout keeps file
//   membership stable, which lets the update command rebuild only the files that hold a changed item.
// - The sitemap index writes lastmod as a date only (no time), so several updates on one day don't move it.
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
        case "update":
            await UpdateAsync(ctx);
            return 0;
        case "verify":
            Console.WriteLine($"Verifying {ctx.Shop} sitemaps in {SitemapPaths.ShopFolder(ctx.OutputRoot, ctx.Shop)}");
            // The format comes from the last daily run (localized needs the extra checks).
            var published = SitemapState.Load(ctx.OutputRoot, ctx.Shop);
            var localizedImages = published is { Format: "localized" } ? published.ImageBaseUrl : null;
            var report = await SitemapValidator.ValidateAsync(ctx.ConnectionString, ctx.Shop,
                SitemapPaths.ShopFolder(ctx.OutputRoot, ctx.Shop), ctx.BaseUrl, ctx.WebUrl, ctx.GetInt("http-samples") ?? 20, SitemapTime.LastmodOffset,
                localizedImages);
            SitemapValidator.Print(report);
            return report.Ok ? 0 : 1;
        default:
            Console.WriteLine("""
                ZenShop.Sitemaps.XWebSitemap <command> --shop zenluxe|zenplus [options]

                Commands:
                  generate   Write the shop's product sitemaps and sitemap index, then publish them.
                  update     Rebuild only the sitemap files that hold an item changed since the last generate/update
                             (daily layout only), then the index.
                  verify     Check the published sitemaps against the database (and the web app, if running).

                Options:
                  --layout daily|id         daily (default): files per JST listing day (parts of up to 50k), stable membership.
                                            id: consecutive 50k chunks of Listed items in Id order (baseline).
                  --format basic|localized  basic (default): one <url> per product at /product/p/..., written by X.Web.Sitemap.
                                            localized: the live sites' format, one <url> per product and language
                                            (/en/, /hk/) with hreflang alternates and the main image (daily layout only).
                  --image-base-url URL      localized: image host prefix (default: ImageBaseUrl in appsettings).
                  --workers N               update: files built at once (default: CPU cores / 4, at most 3).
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
    var format = SitemapFormat.Parse(ctx.Get("format"));
    var imageBaseUrl = ctx.ImageBaseUrl;
    if (format != SitemapFormat.Basic && (layout != "daily" || unescaped))
        throw new ArgumentException($"--format {format.Name} works with the daily layout and escaped URLs only.");
    Console.WriteLine($"{Tool}: generating {shop} sitemaps ({format.Name} format, {layout} layout, {(gzip ? "gzip" : "uncompressed")}{(unescaped ? ", UNESCAPED URLs" : "")}) for {baseUrl}");

    var stats = new RunStats();
    var publisher = new SitemapPublisher(ctx.OutputRoot, shop);
    await using var db = NpgsqlDataSource.Create(ctx.ConnectionString);

    var watermark = await SitemapState.ReadWatermarkAsync(db, shop);
    Url ToUrl(int sellerId, string sku, DateTime updatedAt) => MakeUrl(baseUrl, unescaped, sellerId, sku, updatedAt);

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
                var items = await ListingDayReader.ReadDayAsync(db, shop, day, details: format.Details);
                for (var part = 0; part * format.PartSize < items.Count; part++)
                {
                    var slice = PartSlice(items, part, format);
                    if (!slice.Any(i => i.Status == ItemStatus.Listed)) continue; // everything in this part has closed: no file
                    var name = SitemapFile.Name(DailyName(day, part), gzip);
                    urls += await WritePartAsync(format, slice, Path.Combine(publisher.StagingFolder, name), baseUrl, unescaped, imageBaseUrl);
                    sitemaps.Add(new SitemapInfo(new Uri(SitemapPaths.PublicUrl(baseUrl, name)), SitemapTime.ForLibrary(slice.Max(i => i.UpdatedAt))));
                    Console.Write($"\r  {sitemaps.Count} files, {urls:N0} URLs, {stats.Elapsed.TotalSeconds:F1}s   ");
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
        // Only the daily layout can be updated incrementally; any other run makes the next update refuse.
        if (layout == "daily") new SitemapState(watermark, baseUrl, gzip, unescaped, format.Name, imageBaseUrl).Save(ctx.OutputRoot, shop);
        else SitemapState.Delete(ctx.OutputRoot, shop);
    }
    catch
    {
        publisher.Abandon();
        throw;
    }

    stats.Print(Tool, publisher.FinalFolder, urls);
}

static Url MakeUrl(string baseUrl, bool unescaped, int sellerId, string sku, DateTime updatedAt) => new()
{
    Location = unescaped ? $"{baseUrl}{ProductUrl.PathPrefix}{sellerId}:{sku}" : ProductUrl.Absolute(baseUrl, sellerId, sku),
    TimeStamp = SitemapTime.ForLibrary(updatedAt), // JST wall clock → written as +09:00
    Priority = Priority,
};

static string DailyName(DateTime day, int part) => $"sitemap-{day:yyyy-MM-dd}-{part + 1}";

// One part of a listing day: the day's items [part*PartSize, (part+1)*PartSize), closed ones included, so that an
// item never changes part. The file's lastmod is the newest UpdatedAt in the slice. Shared by generate and update,
// so an updated file is byte-identical to what a full generate would write.
static List<DayItem> PartSlice(List<DayItem> dayItems, int part, SitemapFormat format)
{
    var start = part * format.PartSize;
    return dayItems.GetRange(start, Math.Min(format.PartSize, dayItems.Count - start));
}

// Writes the Listed items of a part in the given format; returns the number of <url> entries.
static async Task<int> WritePartAsync(SitemapFormat format, List<DayItem> slice, string path, string baseUrl, bool unescaped, string imageBaseUrl)
{
    if (format == SitemapFormat.Localized) return LocalizedSitemapWriter.Write(path, slice, baseUrl, imageBaseUrl);
    var listed = slice.Where(i => i.Status == ItemStatus.Listed).Select(i => MakeUrl(baseUrl, unescaped, i.SellerId, i.Sku, i.UpdatedAt)).ToList();
    await SitemapFile.WriteAsync(new Sitemap(listed).ToXml(), path);
    return listed.Count;
}

// Incremental rebuild of the daily layout. Finds the items changed since the last run (UpdatedAt index), maps each
// to its listing day and part, and rewrites only those files plus the index. Each file is replaced by an atomic
// rename, so the web server never serves a half-written file. Files whose items have all closed are deleted
// after the new index is in place.
static async Task UpdateAsync(ToolContext ctx)
{
    SitemapTime.RequireJstProcess();
    var total = Stopwatch.StartNew();
    var shop = ctx.Shop;
    var state = SitemapState.Load(ctx.OutputRoot, shop)
        ?? throw new InvalidOperationException($"No daily-layout run to update. Run first: generate --shop {shop.Slug()}");
    var folder = SitemapPaths.ShopFolder(ctx.OutputRoot, shop);
    var indexPath = Path.Combine(folder, SitemapPaths.IndexFileName);
    if (!File.Exists(indexPath)) throw new InvalidOperationException($"{indexPath} is missing. Run: generate --shop {shop.Slug()}");
    var format = SitemapFormat.Parse(state.Format);
    Console.WriteLine($"{Tool}: updating {shop} sitemaps ({format.Name} format) changed since {state}");
    foreach (var stale in Directory.GetFiles(folder, ".tmp-*")) File.Delete(stale); // left by an update that crashed

    await using var db = NpgsqlDataSource.Create(ctx.ConnectionString);
    var newWatermark = await SitemapState.ReadWatermarkAsync(db, shop);

    // 1. What changed: ids and listing days of items updated after the watermark.
    var changed = new List<(long Id, DateTime Day)>();
    await using (var cmd = db.CreateCommand("""
        SELECT i.id, date_trunc('day', i.listed_at) FROM item i JOIN seller s ON s.id = i.seller_id
        WHERE i.updated_at > @since AND s.shop = @shop
        """))
    {
        cmd.Parameters.AddWithValue("since", state.Watermark);
        cmd.Parameters.AddWithValue("shop", (short)shop);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) changed.Add((r.GetInt64(0), r.GetDateTime(1)));
    }
    var findTime = total.Elapsed;
    var days = changed.GroupBy(c => c.Day).OrderBy(g => g.Key).ToList();
    Console.WriteLine($"  {changed.Count:N0} changed items on {days.Count} listing days (found in {findTime.TotalSeconds:F2}s)");
    if (changed.Count == 0)
    {
        Console.WriteLine("  nothing to do");
        return;
    }

    // 2. Rebuild the parts that hold a changed item. One reader loads the affected days one at a time and queues each
    //    affected part's slice of items; a few workers build the files. The short queue bounds memory: only a few
    //    days and parts are held at once, like generate's one-file-at-a-time.
    var index = ReadIndex(indexPath);
    // Files built at once. Each 50k-URL file makes X.Web.Sitemap allocate ~140 MB (it serializes to one string),
    // so more workers trade memory for speed; see the performance test in the README.
    var workers = Math.Max(1, ctx.GetInt("workers") ?? Math.Clamp(Environment.ProcessorCount / 4, 1, 3));
    var queue = System.Threading.Channels.Channel.CreateBounded<(DateTime Day, int Part, List<DayItem> Slice)>(workers);
    var readTime = TimeSpan.Zero;
    var reader = Task.Run(async () =>
    {
        try
        {
            foreach (var day in days)
            {
                var t = Stopwatch.StartNew();
                var items = await ListingDayReader.ReadDayAsync(db, shop, day.Key, details: format.Details);
                var position = new Dictionary<long, int>(items.Count);
                for (var i = 0; i < items.Count; i++) position[items[i].Id] = i;
                var parts = day.Select(c => position.TryGetValue(c.Id, out var p) ? p / format.PartSize : -1)
                               .Where(p => p >= 0).Distinct().Order().ToList();
                readTime += t.Elapsed;
                foreach (var part in parts)
                    await queue.Writer.WriteAsync((day.Key, part, PartSlice(items, part, format)));
            }
            queue.Writer.Complete();
        }
        catch (Exception e) { queue.Writer.Complete(e); }
    });
    var results = new System.Collections.Concurrent.ConcurrentBag<PartResult>();
    var buildStart = total.Elapsed;
    await Parallel.ForEachAsync(queue.Reader.ReadAllAsync(), new ParallelOptions { MaxDegreeOfParallelism = workers }, async (w, ct) =>
    {
        var name = SitemapFile.Name(DailyName(w.Day, w.Part), state.Gzip);
        var path = Path.Combine(folder, name);
        var lastChange = w.Slice.Max(i => i.UpdatedAt);
        if (!w.Slice.Any(i => i.Status == ItemStatus.Listed))
        {
            results.Add(new PartResult(name, "removed", lastChange, 0, 0));
            return;
        }

        // The temp name keeps the real extension: the writers gzip by name.
        var tmp = Path.Combine(folder, $".tmp-{Environment.ProcessId}-{name}");
        File.Delete(tmp);
        var count = await WritePartAsync(format, w.Slice, tmp, state.BaseUrl, state.Unescaped, state.ImageBaseUrl);
        var existed = File.Exists(path);
        if (existed && SitemapFile.SameContent(tmp, path))
        {
            File.Delete(tmp);
            results.Add(new PartResult(name, "identical", lastChange, count, 0));
        }
        else
        {
            var size = new FileInfo(tmp).Length;
            File.Move(tmp, path, overwrite: true);
            results.Add(new PartResult(name, existed ? "changed" : "added", lastChange, count, size));
        }
    });
    List<string> Names(string kind) => results.Where(r => r.Kind == kind).Select(r => r.Name).Order(StringComparer.Ordinal).ToList();
    var (added, rewritten, same) = (Names("added"), Names("changed"), Names("identical"));
    var removed = Names("removed").Where(index.ContainsKey).ToList();
    foreach (var r in results) { if (r.Kind == "removed") index.Remove(r.Name); else index[r.Name] = r.LastChange; }
    var urls = results.Sum(r => r.Urls);
    var bytes = results.Sum(r => r.Bytes);
    await reader;
    var rebuildTime = total.Elapsed - buildStart;

    // 3. New index (atomic replace), then delete the files it no longer lists, then remember the new watermark.
    var entries = index.OrderBy(e => SortKey(e.Key), StringComparer.Ordinal)
        .Select(e => new SitemapInfo(new Uri(SitemapPaths.PublicUrl(state.BaseUrl, e.Key)), SitemapTime.ForLibrary(e.Value)))
        .ToList();
    var tmpIndex = $".tmp-{Environment.ProcessId}-{SitemapPaths.IndexFileName}";
    File.Delete(Path.Combine(folder, tmpIndex));
    new SitemapIndexGenerator().GenerateSitemapIndex(entries, folder, tmpIndex);
    File.Move(Path.Combine(folder, tmpIndex), indexPath, overwrite: true);
    foreach (var name in removed) File.Delete(Path.Combine(folder, name));
    (state with { Watermark = newWatermark }).Save(ctx.OutputRoot, shop);

    var filesTotal = index.Count;
    Console.WriteLine($"  rebuilt {added.Count + rewritten.Count + same.Count} of {filesTotal + removed.Count} files ({urls:N0} URLs): " +
                      $"{rewritten.Count} changed, {added.Count} added, {removed.Count} removed, {same.Count} identical");
    foreach (var (label, names) in new[] { ("changed", rewritten), ("added", added), ("removed", removed) })
        if (names.Count > 0) Console.WriteLine($"    {label}: {(names.Count <= 8 ? string.Join(", ", names) : string.Join(", ", names.Take(6)) + $", ... ({names.Count - 6} more)")}");
    Console.WriteLine($"  {bytes / 1024.0 / 1024:N1} MB written, index rewritten ({filesTotal} files); " +
                      $"reading and rebuilding took {rebuildTime.TotalSeconds:F2}s ({readTime.TotalSeconds:F2}s of it reading {days.Count} days, {workers} files built at a time)");
    Console.WriteLine($"{Tool}: update done in {total.Elapsed.TotalSeconds:F2}s, peak working set {Process.GetCurrentProcess().PeakWorkingSet64 / 1024 / 1024} MB; now includes changes up to {state with { Watermark = newWatermark }}");
}

// The published index as file name → lastmod (JST wall clock).
static Dictionary<string, DateTime> ReadIndex(string path)
{
    XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    return XDocument.Load(path).Root!.Elements(ns + "sitemap").ToDictionary(
        e => Path.GetFileName(new Uri(e.Element(ns + "loc")!.Value).AbsolutePath),
        e => DateTimeOffset.Parse(e.Element(ns + "lastmod")!.Value, CultureInfo.InvariantCulture).ToOffset(Jst.Offset).DateTime);
}

// Index order: by listing day, then part number (so part 10 sorts after part 9).
static string SortKey(string name) =>
    Regex.Match(name, @"^sitemap-(\d{4}-\d{2}-\d{2})-(\d+)\.") is { Success: true } m ? $"{m.Groups[1].Value}-{int.Parse(m.Groups[2].Value):D6}" : name;


internal sealed record PartResult(string Name, string Kind, DateTime LastChange, long Urls, long Bytes);
