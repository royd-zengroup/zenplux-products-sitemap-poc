using ZenShop.Data.Entities;

namespace ZenShop.Web;

public sealed class ShopSiteSettings
{
    /// <summary>Base for canonical URLs, e.g. https://zenplus.example. Empty: use the request's scheme and host.</summary>
    public string BaseUrl { get; set; } = "";
    /// <summary>Host names that select this shop, e.g. zenplus.localhost.</summary>
    public string[] Hosts { get; set; } = [];
}

/// <summary>Picks the shop for a request: by host name first, otherwise the configured default ("Shop").</summary>
public sealed class ShopResolver
{
    private readonly Shop _default;
    private readonly Dictionary<Shop, ShopSiteSettings> _sites;
    private readonly Dictionary<string, Shop> _byHost = new(StringComparer.OrdinalIgnoreCase);

    public ShopResolver(IConfiguration config)
    {
        _default = ShopParser.Parse(config["Shop"] ?? throw new InvalidOperationException("Configure Shop = ZenLuxe or ZenPlus."));
        _sites = Enum.GetValues<Shop>().ToDictionary(s => s, s => config.GetSection($"Shops:{s}").Get<ShopSiteSettings>() ?? new());
        foreach (var (shop, site) in _sites)
            foreach (var host in site.Hosts) _byHost[host] = shop;
    }

    public Shop Resolve(HttpRequest request) => _byHost.GetValueOrDefault(request.Host.Host, _default);

    public string BaseUrl(Shop shop, HttpRequest request) =>
        _sites[shop].BaseUrl is { Length: > 0 } b ? b.TrimEnd('/') : $"{request.Scheme}://{request.Host}";
}
