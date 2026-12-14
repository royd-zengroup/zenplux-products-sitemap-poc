using ZenShop.Data.Entities;
using ZenShop.Sitemaps.Common;

namespace ZenShop.Web;

/// <summary>
/// Serves each shop's sitemaps from its own folder: on ZenPlus, /sitemaps/x.xml is wwwroot/sitemaps/zenplus/x.xml.
/// robots.txt points to the shop's sitemap index once one has been generated.
/// </summary>
public static class SitemapEndpoints
{
    /// <summary>Rewrites /sitemaps/{file} to /sitemaps/{shop}/{file}; call before UseStaticFiles.</summary>
    public static IApplicationBuilder UseShopSitemaps(this IApplicationBuilder app) => app.Use((ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/sitemaps", out var rest) && rest.HasValue && rest != "/")
        {
            var shop = ctx.RequestServices.GetRequiredService<ShopResolver>().Resolve(ctx.Request);
            ctx.Request.Path = $"/sitemaps/{shop.Slug()}{rest}";
        }
        return next(ctx);
    });

    public static void MapRobotsTxt(this IEndpointRouteBuilder app) =>
        app.MapGet("/robots.txt", (HttpRequest req, ShopResolver shops, IWebHostEnvironment env) =>
        {
            var shop = shops.Resolve(req);
            var index = Path.Combine(SitemapPaths.ShopFolder(Path.Combine(env.WebRootPath, "sitemaps"), shop), SitemapPaths.IndexFileName);
            var body = "User-agent: *\nAllow: /\n";
            if (File.Exists(index))
                body += $"\nSitemap: {shops.BaseUrl(shop, req)}{SitemapPaths.UrlPrefix}{SitemapPaths.IndexFileName}\n";
            return Results.Text(body, "text/plain; charset=utf-8");
        });
}
