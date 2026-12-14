using ZenShop.Data.Entities;

namespace ZenShop.Sitemaps.Common;

/// <summary>
/// Where sitemaps live, shared by every generator and by ZenShop.Web.
/// Files for a shop go in <c>{root}/{shop}/</c> on disk and are served at <c>/sitemaps/{file}</c> on that shop's host.
/// </summary>
public static class SitemapPaths
{
    public const string IndexFileName = "sitemap-index.xml";
    public const string UrlPrefix = "/sitemaps/";

    /// <summary>Max URLs per sitemap file allowed by the sitemaps.org protocol.</summary>
    public const int MaxUrlsPerFile = 50_000;

    /// <summary>Max uncompressed size of one sitemap file allowed by the protocol.</summary>
    public const long MaxFileBytes = 50L * 1024 * 1024;

    public static string ShopFolder(string root, Shop shop) => Path.Combine(root, shop.Slug());

    public static string PublicUrl(string baseUrl, string fileName) => baseUrl.TrimEnd('/') + UrlPrefix + fileName;

    /// <summary>
    /// Resolves a configured output root. Relative paths are taken from the repository root
    /// (the folder holding ZenShop.SitemapPoc.sln), so the tools work from any working directory.
    /// </summary>
    public static string ResolveRoot(string configured)
    {
        if (Path.IsPathRooted(configured)) return configured;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ZenShop.SitemapPoc.sln")))
                return Path.GetFullPath(Path.Combine(dir.FullName, configured));
        return Path.GetFullPath(configured);
    }
}
