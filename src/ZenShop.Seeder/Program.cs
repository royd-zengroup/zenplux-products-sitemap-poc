using ZenShop.Seeder;
using ZenShop.Seeder.Commands;

try
{
    var cli = new Cli(args);
    switch (cli.Command)
    {
        case "migrate": await MigrateCommand.RunAsync(cli.ConnectionString); break;
        case "seed": await SeedCommand.RunAsync(cli); break;
        case "simulate-day": await SimulateDayCommand.RunAsync(cli); break;
        case "read-listed": await ReadListedCommand.RunAsync(cli); break;
        case "verify-web": return await VerifyWebCommand.RunAsync(cli);
        case "stats": await StatsCommand.RunAsync(cli); break;
        case "changes": await ChangesCommand.RunAsync(cli); break;
        case "help": Console.WriteLine(Cli.Help); break;
        default:
            Console.Error.WriteLine($"Unknown command '{cli.Command}'.\n");
            Console.WriteLine(Cli.Help);
            return 2;
    }
    return 0;
}
catch (Exception e) when (e is ArgumentException or InvalidOperationException or Npgsql.NpgsqlException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 1;
}
