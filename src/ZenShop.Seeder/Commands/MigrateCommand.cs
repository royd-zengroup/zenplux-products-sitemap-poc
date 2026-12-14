using Microsoft.EntityFrameworkCore;
using ZenShop.Data;

namespace ZenShop.Seeder.Commands;

internal static class MigrateCommand
{
    /// <summary>Creates the database if needed and applies pending migrations.</summary>
    public static async Task RunAsync(string connectionString)
    {
        await using var db = ZenShopDb.CreateContext(connectionString);
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        await db.Database.MigrateAsync();
        Console.WriteLine(pending.Count == 0
            ? "Database is up to date."
            : $"Applied migrations: {string.Join(", ", pending)}");
    }
}
