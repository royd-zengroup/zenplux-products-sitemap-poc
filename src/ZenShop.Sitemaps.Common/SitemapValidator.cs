using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml;
using Npgsql;
using ZenShop.Data;
using ZenShop.Data.Entities;
using ZenShop.Data.Queries;

namespace ZenShop.Sitemaps.Common;

/// <summary>
/// Checks a shop's published sitemaps against the database, the same way for every tool:
/// protocol limits, URL escaping, exactly the Listed items (no missing, extra or duplicate URLs),
/// lastmod = UpdatedAt (JST) written with the required offset, and optionally that a sample of URLs resolves
/// on the running web app.
/// </summary>
public static partial class SitemapValidator
{
    private const string Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private const string XhtmlNs = "http://www.w3.org/1999/xhtml";
    private const string ImageNs = "http://www.google.com/schemas/sitemap-image/1.1";

    [GeneratedRegex(@"^[a-z0-9]+(?:-[a-z0-9]+)*$")]
    private static partial Regex ValidSlug();

    // RFC 3986 path characters: unreserved, sub-delims, ':' '@', or a %XX escape. Anything else (space, '#', '?',
    // non-ASCII, a bare '%') makes the URL invalid or changes its meaning.
    [GeneratedRegex(@"^(?:[A-Za-z0-9\-._~!$&'()*+,;=:@]|%[0-9A-Fa-f]{2})+$")]
    private static partial Regex ValidPathSegment();

    public sealed class Report
    {
        public long Expected, Found, Duplicates, Unexpected, BadEscaping, LastModMismatch, LastModMissing, WrongOffset, Missing;
        public long BadSlug, BadAlternates, MissingImage; public bool Localized;
        public int Files, MaxUrlsInFile; public long MaxFileBytes;
        public readonly List<string> Errors = [];
        public readonly List<string> Samples = [];
        public readonly SortedDictionary<string, long> Priorities = new(), ChangeFreqs = new(), Offsets = new();
        public bool Ok => Errors.Count == 0;
        public void Error(string msg) { if (Errors.Count < 200) Errors.Add(msg); }
        public void Sample(string msg) { if (Samples.Count < 20) Samples.Add(msg); }
    }

    /// <param name="requiredOffset">Zone every lastmod must be written in, e.g. "+09:00"; null accepts any.</param>
    /// <param name="localizedImageBaseUrl">
    /// Set for the localized format (/{lang}/{slug}/p/..., one &lt;url&gt; per product and language, hreflang alternates,
    /// main image); the image host prefix every &lt;image:loc&gt; must start with. Null for the basic format.
    /// </param>
    public static async Task<Report> ValidateAsync(string connectionString, Shop shop, string folder, string baseUrl, string? webUrl,
                                                   int httpSamples, string? requiredOffset, string? localizedImageBaseUrl = null)
    {
        var sw = Stopwatch.StartNew();
        var report = new Report { Localized = localizedImageBaseUrl is not null };
        baseUrl = baseUrl.TrimEnd('/');
        var productPrefix = baseUrl + ProductUrl.PathPrefix;
        var sitemapPrefix = baseUrl + SitemapPaths.UrlPrefix;

        // 1. What should be in the sitemaps: every Listed item, keyed by "sellerId:sku" (decoded).
        await using var db = NpgsqlDataSource.Create(connectionString);
        var expected = new Dictionary<string, DateTime>();
        await foreach (var batch in ListedItemReader.ReadBatchesAsync(db, shop))
            foreach (var i in batch) expected[$"{i.SellerId}:{i.Sku}"] = i.UpdatedAt;
        report.Expected = expected.Count * (report.Localized ? SiteLanguages.All.Count : 1);
        Console.WriteLine($"  loaded {expected.Count:N0} Listed items from the database in {sw.Elapsed.TotalSeconds:F1}s");

        // 2. The index.
        var indexPath = Path.Combine(folder, SitemapPaths.IndexFileName);
        if (!File.Exists(indexPath)) { report.Error($"missing {indexPath}"); return report; }
        var sitemapFiles = new List<string>();
        using (var r = XmlReader.Create(indexPath))
        {
            r.MoveToContent();
            if (r.LocalName != "sitemapindex" || r.NamespaceURI != Ns) report.Error($"index root is <{r.Name} xmlns=\"{r.NamespaceURI}\">");
            while (r.ReadToFollowing("loc", Ns))
            {
                var loc = r.ReadElementContentAsString().Trim();
                if (!loc.StartsWith(sitemapPrefix, StringComparison.Ordinal)) { report.Error($"index entry outside {sitemapPrefix}: {loc}"); continue; }
                var file = Path.Combine(folder, loc[sitemapPrefix.Length..]);
                if (!File.Exists(file)) report.Error($"index entry has no file: {loc}");
                else sitemapFiles.Add(file);
            }
        }
        if (sitemapFiles.Count > SitemapPaths.MaxUrlsPerFile) report.Error($"index lists {sitemapFiles.Count} sitemaps (max {SitemapPaths.MaxUrlsPerFile})");
        var unreferenced = Directory.GetFiles(folder).Select(Path.GetFullPath)
            .Except(sitemapFiles.Select(Path.GetFullPath).Append(Path.GetFullPath(indexPath))).ToList();
        foreach (var f in unreferenced) report.Error($"file not in index: {Path.GetFileName(f)}");
        report.Files = sitemapFiles.Count;

        // 3. Every URL in every sitemap.
        var seen = new HashSet<string>((int)report.Expected);
        var oddLocs = new List<string>();
        var allLocs = new List<string>();
        foreach (var file in sitemapFiles)
        {
            var count = 0;
            // The 50 MB limit is on the uncompressed size, so count the bytes after gunzip.
            using var counted = new CountingStream(SitemapFile.OpenRead(file));
            using (var r = XmlReader.Create(counted))
            {
            r.MoveToContent();
            if (r.LocalName != "urlset" || r.NamespaceURI != Ns) report.Error($"{Path.GetFileName(file)}: root is <{r.Name} xmlns=\"{r.NamespaceURI}\">");
            while (r.ReadToFollowing("url", Ns))
            {
                count++;
                string? loc = null, lastmod = null, imageLoc = null;
                var links = new List<(string HrefLang, string Href)>(4);
                using (var u = r.ReadSubtree())
                {
                    // ReadElementContentAsString already moves to the next node, so only call Read() when nothing was
                    // consumed; otherwise elements written without whitespace between them would be skipped.
                    u.Read();
                    while (!u.EOF)
                    {
                        if (u.NodeType == XmlNodeType.Element && u.Depth == 1 && u.NamespaceURI == Ns)
                        {
                            switch (u.LocalName)
                            {
                                case "loc": loc = u.ReadElementContentAsString().Trim(); continue;
                                case "lastmod": lastmod = u.ReadElementContentAsString().Trim(); continue;
                                case "priority": Tally(report.Priorities, u.ReadElementContentAsString().Trim()); continue;
                                case "changefreq": Tally(report.ChangeFreqs, u.ReadElementContentAsString().Trim()); continue;
                            }
                        }
                        else if (u.NodeType == XmlNodeType.Element && u.Depth == 1 && u.NamespaceURI == XhtmlNs && u.LocalName == "link")
                        {
                            if (u.GetAttribute("rel") == "alternate") links.Add((u.GetAttribute("hreflang") ?? "", u.GetAttribute("href") ?? ""));
                        }
                        else if (u.NodeType == XmlNodeType.Element && u.Depth == 2 && u.NamespaceURI == ImageNs && u.LocalName == "loc")
                        {
                            imageLoc = u.ReadElementContentAsString().Trim();
                            continue;
                        }
                        u.Read();
                    }
                }
                report.Found++;
                if (loc is null) { report.Error($"{Path.GetFileName(file)}: <url> without <loc>"); continue; }
                if (report.Localized) CheckLocalized(report, loc, links, imageLoc, baseUrl, localizedImageBaseUrl!);
                CheckLoc(report, loc, lastmod, report.Localized ? baseUrl : productPrefix, expected, seen, requiredOffset, report.Localized);
                if (allLocs.Count < 1_000_000) allLocs.Add(loc);
                if (oddLocs.Count < 10_000 && loc.Contains('%')) oddLocs.Add(loc);
            }
            }
            var bytes = counted.BytesRead;
            report.MaxFileBytes = Math.Max(report.MaxFileBytes, bytes);
            if (bytes > SitemapPaths.MaxFileBytes) report.Error($"{Path.GetFileName(file)} is {bytes:N0} bytes uncompressed (max {SitemapPaths.MaxFileBytes:N0})");
            report.MaxUrlsInFile = Math.Max(report.MaxUrlsInFile, count);
            if (count > SitemapPaths.MaxUrlsPerFile) report.Error($"{Path.GetFileName(file)} has {count:N0} URLs (max {SitemapPaths.MaxUrlsPerFile:N0})");
        }

        report.Missing = report.Expected - seen.Count;
        if (report.Missing > 0)
        {
            report.Error($"{report.Missing:N0} Listed item URLs are missing from the sitemaps");
            var langs = report.Localized ? SiteLanguages.All.Select(l => l.PathSegment + "|").ToList() : [""];
            foreach (var k in expected.Keys.SelectMany(k => langs.Select(l => l + k)).Where(k => !seen.Contains(k)).Take(5)) report.Sample($"missing: {k}");
        }
        Console.WriteLine($"  checked {report.Found:N0} URLs in {report.Files} files in {sw.Elapsed.TotalSeconds:F1}s");

        // 4. Optional HTTP spot check against the running web app.
        if (webUrl is { Length: > 0 } && httpSamples > 0)
            await HttpCheckAsync(report, baseUrl, webUrl.TrimEnd('/'), allLocs, oddLocs, httpSamples);

        return report;
    }

    private static void CheckLoc(Report report, string loc, string? lastmod, string productPrefix,
                                 Dictionary<string, DateTime> expected, HashSet<string> seen, string? requiredOffset, bool localized)
    {
        if (!loc.StartsWith(productPrefix, StringComparison.Ordinal))
        {
            report.Unexpected++; report.Error($"URL outside {productPrefix}: {loc}"); return;
        }
        var rest = loc[productPrefix.Length..];
        var seenPrefix = "";
        if (localized)
        {
            // /{lang}/{slug}/p/{sellerId}:{sku}: language and slug are checked in CheckLocalized.
            if (!ProductUrl.TrySplitLocalized("/" + rest.TrimStart('/'), out var lang, out _, out var after))
            {
                report.Unexpected++; report.Error($"not a localized product URL: {loc}"); return;
            }
            seenPrefix = lang + "|";
            rest = after;
        }
        if (!ValidPathSegment().IsMatch(rest))
        {
            report.BadEscaping++; report.Error($"not correctly escaped: {loc}");
        }
        if (!ProductUrl.TryParse(rest, out var sellerId, out var sku))
        {
            report.Unexpected++; report.Error($"not a product URL: {loc}"); return;
        }
        var key = $"{sellerId}:{sku}";
        if (!seen.Add(seenPrefix + key)) { report.Duplicates++; report.Error($"duplicate: {loc}"); return; }
        if (!expected.TryGetValue(key, out var updatedAt))
        {
            report.Unexpected++; report.Error($"not a Listed item (sold, gone or mis-escaped): {loc}"); return;
        }
        if (lastmod is null)
        {
            // Optional in the protocol, but required here: UpdatedAt is what tells crawlers an item changed.
            report.LastModMissing++;
            if (report.LastModMissing <= 5) report.Error($"no <lastmod>: {loc}");
            return;
        }
        // updatedAt is JST wall clock. A lastmod without an offset is also taken as JST (company convention),
        // but is still reported when an offset is required.
        var offset = OffsetOf(lastmod);
        Tally(report.Offsets, offset);
        if (requiredOffset is not null && offset != requiredOffset)
        {
            report.WrongOffset++;
            if (report.WrongOffset <= 5) report.Error($"lastmod {lastmod} is not written in {requiredOffset} for {loc}");
        }
        DateTime lastmodJst;
        try { lastmodJst = Jst.Parse(lastmod); }
        catch (FormatException) { lastmodJst = DateTime.MinValue; }
        if (Math.Abs((lastmodJst - updatedAt).TotalSeconds) >= 1)
        {
            report.LastModMismatch++;
            if (report.LastModMismatch <= 5) report.Error($"lastmod {lastmod} != UpdatedAt {updatedAt:yyyy-MM-ddTHH:mm:ss.FFFFFF} JST for {loc}");
        }
    }

    // The localized format's extras: known language, well-formed slug, hreflang alternates for every language plus
    // x-default that all point to this product with the same slug (one of them being this URL), and a main image.
    private static void CheckLocalized(Report report, string loc, List<(string HrefLang, string Href)> links, string? imageLoc,
                                       string baseUrl, string imageBaseUrl)
    {
        if (!loc.StartsWith(baseUrl + "/", StringComparison.Ordinal) ||
            !ProductUrl.TrySplitLocalized(loc[baseUrl.Length..], out var langSegment, out var slug, out var rest)) return; // reported by CheckLoc
        var lang = SiteLanguages.Find(langSegment);
        if (lang is null || lang.PathSegment != langSegment)
        {
            report.Unexpected++; report.Error($"unknown language '{langSegment}': {loc}");
        }
        if (slug.Length > ProductUrl.MaxSlugLength || !ValidSlug().IsMatch(slug))
        {
            report.BadSlug++; if (report.BadSlug <= 5) report.Error($"bad slug '{slug}': {loc}");
        }
        if (!ProductUrl.TryParse(rest, out var sellerId, out var sku)) return; // reported by CheckLoc

        var expectedLinks = SiteLanguages.All.Select(l => (l.HrefLang, ProductUrl.LocalizedAbsolute(baseUrl, l, slug, sellerId, sku)))
            .Append(("x-default", ProductUrl.LocalizedAbsolute(baseUrl, SiteLanguages.Default, slug, sellerId, sku)))
            .ToList();
        if (links.Count != expectedLinks.Count || !expectedLinks.All(links.Contains) || lang is null ||
            !links.Contains((lang.HrefLang, loc)))
        {
            report.BadAlternates++;
            if (report.BadAlternates <= 5) report.Error($"hreflang alternates [{string.Join(", ", links.Select(l => $"{l.HrefLang}={l.Href}"))}] wrong for {loc}");
        }
        if (imageLoc is null || !imageLoc.StartsWith(imageBaseUrl, StringComparison.Ordinal) || !imageLoc.EndsWith("-large.jpg", StringComparison.Ordinal))
        {
            report.MissingImage++;
            if (report.MissingImage <= 5) report.Error($"missing or unexpected image '{imageLoc}' for {loc}");
        }
    }

    private static async Task HttpCheckAsync(Report report, string baseUrl, string webUrl, List<string> all, List<string> odd, int n)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var rng = new Random(42);
        var picks = Enumerable.Range(0, Math.Min(n, all.Count)).Select(_ => all[rng.Next(all.Count)])
            .Concat(Enumerable.Range(0, Math.Min(n, odd.Count)).Select(_ => odd[rng.Next(odd.Count)]))
            .Prepend(baseUrl + SitemapPaths.UrlPrefix + SitemapPaths.IndexFileName)
            .Distinct().ToList();

        var failed = 0;
        foreach (var url in picks)
        {
            var local = webUrl + url[baseUrl.Length..];
            try
            {
                using var resp = await http.GetAsync(new Uri(local));
                if ((int)resp.StatusCode != 200) { failed++; report.Error($"HTTP {(int)resp.StatusCode}: {local}"); }
            }
            catch (HttpRequestException e) { failed++; report.Error($"HTTP error {e.Message}: {local}"); }
        }

        var expectedLine = $"Sitemap: {baseUrl}{SitemapPaths.UrlPrefix}{SitemapPaths.IndexFileName}";
        try
        {
            var robots = await http.GetStringAsync(webUrl + "/robots.txt");
            if (!robots.Contains(expectedLine)) { failed++; report.Error($"robots.txt has no '{expectedLine}'"); }
        }
        catch (HttpRequestException e) { failed++; report.Error($"HTTP error {e.Message}: {webUrl}/robots.txt"); }
        var total = picks.Count + 1;
        Console.WriteLine($"  HTTP: {total - failed} of {total} requests OK against {webUrl} (index, robots.txt, {picks.Count - 1} product URLs, {Math.Min(n, odd.Count)} with escaped characters)");
    }

    private static void Tally(SortedDictionary<string, long> d, string v) => d[v] = d.GetValueOrDefault(v) + 1;

    /// <summary>"Z", "+09:00", ... or "(none)" for a W3C timestamp; "(date only)" for a plain date.</summary>
    private static string OffsetOf(string lastmod)
    {
        var v = lastmod.Trim();
        if (!v.Contains('T')) return "(date only)";
        if (v.EndsWith('Z') || v.EndsWith('z')) return "Z";
        return Jst.HasOffset(v) && v.Length >= 6 ? v[^6..] : "(none)";
    }

    public static void Print(Report r)
    {
        Console.WriteLine($"  expected {r.Expected:N0}, found {r.Found:N0}, missing {r.Missing:N0}, unexpected {r.Unexpected:N0}, duplicates {r.Duplicates:N0}, " +
                          $"bad escaping {r.BadEscaping:N0}, lastmod mismatches {r.LastModMismatch:N0}, without lastmod {r.LastModMissing:N0}, wrong offset {r.WrongOffset:N0}");
        if (r.Localized)
            Console.WriteLine($"  localized format ({string.Join(", ", SiteLanguages.All.Select(l => l.PathSegment))} per product): " +
                              $"bad slugs {r.BadSlug:N0}, wrong hreflang alternates {r.BadAlternates:N0}, missing images {r.MissingImage:N0}");
        if (r.Offsets.Count > 0) Console.WriteLine($"  lastmod offsets: {string.Join(", ", r.Offsets.Select(p => $"{p.Key} ×{p.Value:N0}"))}");
        Console.WriteLine($"  {r.Files} files, max {r.MaxUrlsInFile:N0} URLs and {r.MaxFileBytes / 1024.0 / 1024:N1} MB (uncompressed) per file");
        if (r.Priorities.Count > 0) Console.WriteLine($"  <priority> values: {string.Join(", ", r.Priorities.Select(p => $"{p.Key} ×{p.Value:N0}"))}");
        if (r.ChangeFreqs.Count > 0) Console.WriteLine($"  <changefreq> values: {string.Join(", ", r.ChangeFreqs.Select(p => $"{p.Key} ×{p.Value:N0}"))}");
        foreach (var e in r.Errors.Take(20)) Console.WriteLine($"  ERROR {e}");
        if (r.Errors.Count > 20) Console.WriteLine($"  ... {r.Errors.Count - 20} more errors");
        foreach (var s in r.Samples) Console.WriteLine($"  {s}");
        Console.WriteLine(r.Ok ? "  Sitemaps are valid." : "  Sitemaps have errors.");
    }
}

/// <summary>Read-only pass-through stream that counts the bytes read.</summary>
internal sealed class CountingStream(Stream inner) : Stream
{
    public long BytesRead { get; private set; }
    public override int Read(byte[] buffer, int offset, int count) { var n = inner.Read(buffer, offset, count); BytesRead += n; return n; }
    public override int Read(Span<byte> buffer) { var n = inner.Read(buffer); BytesRead += n; return n; }
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => BytesRead; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
}
