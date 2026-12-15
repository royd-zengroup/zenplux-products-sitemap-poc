using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using ZenShop.Data;
using ZenShop.Data.Entities;

namespace ZenShop.Web;

public static class ProductEndpoint
{
    public static void MapProductPages(this IEndpointRouteBuilder app)
    {
        app.MapGet(ProductUrl.PathPrefix + "{**rest}", HandleAsync);
        app.MapGet("/{lang}/{slug}" + ProductUrl.LocalizedMarker + "{**rest}", HandleLocalizedAsync);
    }

    /// <summary>
    /// GET /{lang}/{slug}/p/{sellerId}:{sku}, the live sites' URL form (en, hk). 200 with its own URL as canonical and
    /// hreflang alternates; a wrong or old slug redirects (301) to the right one; closed items 410; otherwise 404.
    /// </summary>
    private static async Task<IResult> HandleLocalizedAsync(HttpContext ctx, ZenShopDbContext db, ShopResolver shops)
    {
        var raw = ctx.Features.Get<IHttpRequestFeature>()?.RawTarget ?? ctx.Request.Path.Value ?? "";
        if (raw.IndexOf('?') is var q and >= 0) raw = raw[..q];
        if (!ProductUrl.TrySplitLocalized(raw, out var langSegment, out var slug, out var rest)) return Results.NotFound();
        if (SiteLanguages.Find(langSegment) is not { } lang) return Results.NotFound();
        if (!ProductUrl.TryParse(rest, out var sellerId, out var sku)) return Results.NotFound();

        var shop = shops.Resolve(ctx.Request);
        var item = await db.Items.AsNoTracking()
            .Where(i => i.Sku == sku)
            .Select(i => new { i.SellerId, i.Title, i.Price, i.Status, SellerName = i.Seller.Name, i.Seller.Shop })
            .FirstOrDefaultAsync(ctx.RequestAborted);

        if (item is null || item.SellerId != sellerId || item.Shop != shop) return Results.NotFound();
        if (item.Status != ItemStatus.Listed) return Results.StatusCode(StatusCodes.Status410Gone);

        var baseUrl = shops.BaseUrl(shop, ctx.Request);
        var rightSlug = ProductUrl.Slug(item.Title);
        if (slug != rightSlug) return Results.Redirect(ProductUrl.LocalizedAbsolute(baseUrl, lang, rightSlug, sellerId, sku), permanent: true);

        var e = (string s) => WebUtility.HtmlEncode(s);
        var alternates = string.Concat(SiteLanguages.All.Select(l =>
            $"""<link rel="alternate" hreflang="{l.HrefLang}" href="{e(ProductUrl.LocalizedAbsolute(baseUrl, l, rightSlug, sellerId, sku))}">""" + "\n"));
        alternates += $"""<link rel="alternate" hreflang="x-default" href="{e(ProductUrl.LocalizedAbsolute(baseUrl, SiteLanguages.Default, rightSlug, sellerId, sku))}">""";
        return Results.Content($"""
            <!DOCTYPE html>
            <html lang="{lang.HrefLang}">
            <head>
            <meta charset="utf-8">
            <title>{e(item.Title)} | {shop}</title>
            <link rel="canonical" href="{e(ProductUrl.LocalizedAbsolute(baseUrl, lang, rightSlug, sellerId, sku))}">
            {alternates}
            </head>
            <body>
            <h1>{e(item.Title)}</h1>
            <p>Price: {item.Price.ToString("0.00", CultureInfo.InvariantCulture)}</p>
            <p>Seller: {e(item.SellerName)} ({sellerId})</p>
            </body>
            </html>
            """, "text/html; charset=utf-8");
    }

    /// <summary>
    /// GET /product/p/{sellerId}:{sku}. The SKU is parsed from the raw request target rather than from
    /// route values, because ASP.NET Core leaves %2F encoded in the path and SKUs may contain '/'.
    /// </summary>
    private static async Task<IResult> HandleAsync(HttpContext ctx, ZenShopDbContext db, ShopResolver shops)
    {
        var raw = ctx.Features.Get<IHttpRequestFeature>()?.RawTarget ?? ctx.Request.Path.Value ?? "";
        if (raw.IndexOf('?') is var q and >= 0) raw = raw[..q];
        if (!raw.StartsWith(ProductUrl.PathPrefix, StringComparison.OrdinalIgnoreCase)) return Results.NotFound();
        if (!ProductUrl.TryParse(raw[ProductUrl.PathPrefix.Length..], out var sellerId, out var sku)) return Results.NotFound();

        var shop = shops.Resolve(ctx.Request);
        var item = await db.Items.AsNoTracking()
            .Where(i => i.Sku == sku)
            .Select(i => new { i.SellerId, i.Title, i.Price, i.Status, SellerName = i.Seller.Name, i.Seller.Shop })
            .FirstOrDefaultAsync(ctx.RequestAborted);

        if (item is null || item.SellerId != sellerId || item.Shop != shop) return Results.NotFound();
        if (item.Status != ItemStatus.Listed) return Results.StatusCode(StatusCodes.Status410Gone);

        var canonical = ProductUrl.Absolute(shops.BaseUrl(shop, ctx.Request), sellerId, sku);
        var e = (string s) => WebUtility.HtmlEncode(s);
        return Results.Content($"""
            <!DOCTYPE html>
            <html lang="en">
            <head>
            <meta charset="utf-8">
            <title>{e(item.Title)} | {shop}</title>
            <link rel="canonical" href="{e(canonical)}">
            </head>
            <body>
            <h1>{e(item.Title)}</h1>
            <p>Price: {item.Price.ToString("0.00", CultureInfo.InvariantCulture)}</p>
            <p>Seller: {e(item.SellerName)} ({sellerId})</p>
            </body>
            </html>
            """, "text/html; charset=utf-8");
    }
}
