using Npgsql;
using ZenShop.Data;
using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Commands;

internal static class StatsCommand
{
    public static async Task RunAsync(Cli cli)
    {
        var shops = cli.Has("shop") ? [cli.RequireShop().Shop] : Enum.GetValues<Shop>();
        await using var conn = new NpgsqlConnection(cli.ConnectionString);
        await conn.OpenAsync();
        foreach (var shop in shops)
        {
            Db.PrintCounts(shop, await Db.CountsByStatusAsync(conn, shop));
            await using var cmd = Db.Command(conn, "SELECT simulated_now, simulated_days FROM shop_state WHERE shop = @shop", ("shop", (short)shop));
            await using var r = await cmd.ExecuteReaderAsync();
            if (await r.ReadAsync()) Console.WriteLine($"  simulated now {Jst.Format(r.GetDateTime(0))} after {r.GetInt32(1)} simulated day(s)");
        }
    }
}
