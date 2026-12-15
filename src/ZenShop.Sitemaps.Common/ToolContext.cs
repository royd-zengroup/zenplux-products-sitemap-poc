using System.Globalization;
using Microsoft.Extensions.Configuration;
using ZenShop.Data;
using ZenShop.Data.Entities;

namespace ZenShop.Sitemaps.Common;

/// <summary>
/// Command line and configuration shared by the sitemap tools:
/// <c>&lt;command&gt; --shop zenluxe|zenplus [--flag value ...]</c> plus appsettings.json next to the executable.
/// </summary>
public sealed class ToolContext
{
    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);

    public string Command { get; }
    public IConfiguration Config { get; }

    public ToolContext(string[] args)
    {
        Command = args.Length > 0 && !args[0].StartsWith("--") ? args[0].ToLowerInvariant() : "help";
        for (var i = Command == "help" ? 0 : 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) throw new ArgumentException($"Unexpected argument '{args[i]}'.");
            var key = args[i][2..];
            _options[key] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
        }

        Config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true)
            .AddEnvironmentVariables()
            .Build();
    }

    public string? Get(string name) => _options.GetValueOrDefault(name);
    public int? GetInt(string name) => Get(name) is { } v ? int.Parse(v.Replace("_", ""), CultureInfo.InvariantCulture) : null;

    public string ConnectionString =>
        Get("connection") ?? Config.GetConnectionString("ZenShop") ?? ZenShopDb.DefaultConnectionString;

    public Shop Shop => ShopParser.Parse(Get("shop") ?? throw new ArgumentException("Missing --shop zenluxe|zenplus."));

    /// <summary>Public base URL used in &lt;loc&gt;, e.g. https://zenplus.example. Must match ZenShop.Web's Shops:X:BaseUrl.</summary>
    public string BaseUrl => Get("base-url") ?? Config[$"Shops:{Shop}:BaseUrl"]
        ?? throw new InvalidOperationException($"Configure Shops:{Shop}:BaseUrl.");

    /// <summary>Where ZenShop.Web serves this shop locally, for HTTP spot checks.</summary>
    public string? WebUrl => Get("web-url") ?? Config[$"Shops:{Shop}:WebUrl"];

    /// <summary>Image host prefix for the localized format's &lt;image:loc&gt;, ending in '/'.</summary>
    public string ImageBaseUrl => (Get("image-base-url") ?? Config["ImageBaseUrl"] ?? "https://static.zenplus.example/images/").TrimEnd('/') + "/";

    /// <summary>Folder that holds one sub-folder per shop. Default: ZenShop.Web's wwwroot/sitemaps.</summary>
    public string OutputRoot => SitemapPaths.ResolveRoot(Get("output") ?? Config["OutputRoot"] ?? "src/ZenShop.Web/wwwroot/sitemaps");
}
