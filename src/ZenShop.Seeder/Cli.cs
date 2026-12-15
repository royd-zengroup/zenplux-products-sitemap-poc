using System.Globalization;
using Microsoft.Extensions.Configuration;
using ZenShop.Data;
using ZenShop.Data.Entities;

namespace ZenShop.Seeder;

/// <summary>Minimal "command --flag value" parser plus configuration loading.</summary>
public sealed class Cli
{
    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);

    public string Command { get; }
    public IConfiguration Config { get; }

    public Cli(string[] args)
    {
        Command = args.Length > 0 && !args[0].StartsWith("--") ? args[0].ToLowerInvariant() : "help";
        for (var i = Command == "help" ? 0 : 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) throw new ArgumentException($"Unexpected argument '{args[i]}'.");
            var key = args[i][2..];
            var value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
            _options[key] = value;
        }

        Config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddEnvironmentVariables()
            .Build();
    }

    public string? Get(string name) => _options.GetValueOrDefault(name);
    public bool Has(string name) => _options.ContainsKey(name);

    public int? GetInt(string name) => Get(name) is { } v ? int.Parse(v.Replace("_", ""), CultureInfo.InvariantCulture) : null;
    public double? GetDouble(string name) => Get(name) is { } v ? double.Parse(v, CultureInfo.InvariantCulture) : null;

    public string ConnectionString =>
        Get("connection") ?? Config.GetConnectionString("ZenShop") ?? ZenShopDb.DefaultConnectionString;

    public ShopContext RequireShop()
    {
        var name = Get("shop") ?? throw new ArgumentException("Missing --shop zenluxe|zenplus.");
        var shop = ShopParser.Parse(name);
        var s = Config.GetSection($"Shops:{shop}").Get<ShopSettings>()
                ?? throw new InvalidOperationException($"No Shops:{shop} section in appsettings.json.");
        s.Items = GetInt("items") ?? s.Items;
        s.Sellers = GetInt("sellers") ?? s.Sellers;
        s.RandomSeed = GetInt("seed") ?? s.RandomSeed;
        s.WebUrl = Get("base-url") ?? s.WebUrl;
        return new ShopContext(shop, s);
    }

    public SeedSettings SeedSettings()
    {
        var s = Config.GetSection("Seed").Get<SeedSettings>() ?? new SeedSettings();
        s.OddSkuRate = GetDouble("odd-sku-rate") ?? s.OddSkuRate;
        s.BatchSize = GetInt("batch-size") ?? s.BatchSize;
        s.Now = Get("now") ?? s.Now;
        return s;
    }

    public SimulateSettings SimulateSettings()
    {
        var s = Config.GetSection("Simulate").Get<SimulateSettings>() ?? new SimulateSettings();
        s.NewItemRate = GetDouble("new-item-rate") ?? s.NewItemRate;
        s.SellRate = GetDouble("sell-rate") ?? s.SellRate;
        s.DelistRate = GetDouble("delist-rate") ?? s.DelistRate;
        s.PriceChangeRate = GetDouble("price-change-rate") ?? s.PriceChangeRate;
        return s;
    }

    public const string Help = """
        ZenShop.Seeder <command> [options]

        Commands:
          migrate                    Create the database and apply EF Core migrations.
          seed          --shop X     Replace shop X's sellers and items with freshly generated data.
          simulate-day  --shop X     Simulate one day of churn (new, sold, expired, delisted, price changes).
          read-listed   --shop X     Read all Listed items in keyset batches and print the timing.
          verify-web    --shop X     Request random Listed / Sold / odd-SKU product URLs from ZenShop.Web.
          stats        [--shop X]    Print item counts per status.
          changes       --shop X     Make random live changes now (sales, delistings, price changes, new listings).

        Options:
          --shop zenluxe|zenplus     Which shop to work on.
          --connection <cs>          Npgsql connection string (default: appsettings.json / ConnectionStrings__ZenShop).
          seed:          --items N  --sellers N  --seed N  --odd-sku-rate 0.01  --batch-size N  --now 2026-12-01T00:00:00 (JST)
          simulate-day:  --days N  --new-item-rate R  --sell-rate R  --delist-rate R  --price-change-rate R
          read-listed:   --batch-size N
          verify-web:    --base-url http://localhost:8180  --samples N
          changes:       --count N (default 20: half sold, 10% delisted, 25% price changes, the rest new)  --report FILE
        """;
}
