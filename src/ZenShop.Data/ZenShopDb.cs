using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ZenShop.Data;

public static class ZenShopDb
{
    /// <summary>Matches docker-compose.yml. Override with ConnectionStrings:ZenShop / ConnectionStrings__ZenShop.</summary>
    public const string DefaultConnectionString =
        "Host=localhost;Port=5432;Database=zenshop;Username=zenshop;Password=zenshop";

    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();

    public static ZenShopDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ZenShopDbContext>();
        Configure(options, connectionString);
        return new ZenShopDbContext(options.Options);
    }
}

/// <summary>Used by <c>dotnet ef</c> to create migrations.</summary>
public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ZenShopDbContext>
{
    public ZenShopDbContext CreateDbContext(string[] args) =>
        ZenShopDb.CreateContext(Environment.GetEnvironmentVariable("ConnectionStrings__ZenShop")
                                ?? ZenShopDb.DefaultConnectionString);
}
