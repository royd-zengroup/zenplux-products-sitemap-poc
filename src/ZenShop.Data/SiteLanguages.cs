namespace ZenShop.Data;

/// <summary>A language version of the sites: the URL path segment and the hreflang code.</summary>
public sealed record SiteLanguage(string PathSegment, string HrefLang);

/// <summary>
/// The language versions both sites serve: /en/ and /hk/. English is the x-default.
/// Product slugs are English for every language, as on the live sites.
/// </summary>
public static class SiteLanguages
{
    public static readonly SiteLanguage English = new("en", "en");
    public static readonly SiteLanguage HongKong = new("hk", "zh-HK");
    public static readonly IReadOnlyList<SiteLanguage> All = [English, HongKong];
    public static SiteLanguage Default => English;

    public static SiteLanguage? Find(string pathSegment) =>
        All.FirstOrDefault(l => string.Equals(l.PathSegment, pathSegment, StringComparison.OrdinalIgnoreCase));
}
