using System.IO.Compression;
using System.Text;
using System.Xml;
using ZenShop.Data;
using ZenShop.Data.Entities;
using ZenShop.Data.Queries;

/// <summary>
/// Writes the live sites' sitemap format, which X.Web.Sitemap can't produce (it has no xhtml:link alternates):
/// one &lt;url&gt; per product and language (/en/, /hk/), each with hreflang alternates for every language plus
/// x-default, and the product's main image. Streams straight into gzip with XmlWriter: no big strings in memory.
/// lastmod is formatted here as +09:00 from the JST wall clock, independent of the process time zone.
/// </summary>
internal static class LocalizedSitemapWriter
{
    private const string SitemapNs = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private const string XhtmlNs = "http://www.w3.org/1999/xhtml";
    private const string ImageNs = "http://www.google.com/schemas/sitemap-image/1.1";

    private static readonly XmlWriterSettings Settings = new()
    {
        Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        Indent = true,
        IndentChars = "  ",
    };

    /// <summary>Writes the Listed items of <paramref name="items"/>; returns the number of &lt;url&gt; entries.</summary>
    public static int Write(string path, IEnumerable<DayItem> items, string baseUrl, string imageBaseUrl)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16);
        using Stream output = path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(file, CompressionLevel.Optimal) : file;
        using var w = XmlWriter.Create(output, Settings);
        w.WriteStartDocument();
        w.WriteStartElement("urlset", SitemapNs);
        w.WriteAttributeString("xmlns", "xhtml", null, XhtmlNs);
        w.WriteAttributeString("xmlns", "image", null, ImageNs);

        var langs = SiteLanguages.All;
        var hrefs = new string[langs.Count];
        var defaultIndex = langs.ToList().IndexOf(SiteLanguages.Default);
        var count = 0;
        foreach (var item in items)
        {
            if (item.Status != ItemStatus.Listed) continue;
            var slug = ProductUrl.Slug(item.Title ?? "");
            for (var l = 0; l < langs.Count; l++) hrefs[l] = ProductUrl.LocalizedAbsolute(baseUrl, langs[l], slug, item.SellerId, item.Sku);
            var lastmod = item.UpdatedAt.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + SitemapTimeOffset;
            var image = item.ImagePath is { } p ? imageBaseUrl + p + "-large.jpg" : null;

            for (var l = 0; l < langs.Count; l++)
            {
                w.WriteStartElement("url", SitemapNs);
                w.WriteElementString("loc", SitemapNs, hrefs[l]);
                w.WriteElementString("lastmod", SitemapNs, lastmod);
                for (var a = 0; a < langs.Count; a++) Alternate(w, langs[a].HrefLang, hrefs[a]);
                Alternate(w, "x-default", hrefs[defaultIndex]);
                if (image is not null)
                {
                    w.WriteStartElement("image", "image", ImageNs);
                    w.WriteElementString("image", "loc", ImageNs, image);
                    w.WriteEndElement();
                }
                w.WriteEndElement();
                count++;
            }
        }
        w.WriteEndElement();
        w.WriteEndDocument();
        return count;
    }

    private const string SitemapTimeOffset = ZenShop.Sitemaps.Common.SitemapTime.LastmodOffset;

    private static void Alternate(XmlWriter w, string hreflang, string href)
    {
        w.WriteStartElement("xhtml", "link", XhtmlNs);
        w.WriteAttributeString("rel", "alternate");
        w.WriteAttributeString("hreflang", hreflang);
        w.WriteAttributeString("href", href);
        w.WriteEndElement();
    }
}
