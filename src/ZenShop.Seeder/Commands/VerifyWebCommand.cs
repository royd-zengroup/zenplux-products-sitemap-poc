using System.Net;
using System.Text.RegularExpressions;
using Npgsql;
using ZenShop.Data;
using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Commands;

/// <summary>
/// Picks random items from the database and requests their product URLs from a running ZenShop.Web:
/// Listed → 200 with a correct canonical tag, closed → 410, wrong seller / other shop → 404.
/// </summary>
internal static partial class VerifyWebCommand
{
    private const string NormalSku = "^[A-Z0-9]{4}-[A-Z0-9]{3}-[0-9]{4}$";

    private sealed record Case(string Kind, int SellerId, string Sku, int ExpectedStatus, bool CheckCanonical);

    public static async Task<int> RunAsync(Cli cli)
    {
        var (shop, s) = cli.RequireShop();
        if (string.IsNullOrEmpty(s.WebUrl)) throw new ArgumentException("Missing --base-url (or Shops:<shop>:WebUrl).");
        var samples = cli.GetInt("samples") ?? 3;

        await using var conn = new NpgsqlConnection(cli.ConnectionString);
        await conn.OpenAsync();

        var cases = new List<Case>();
        async Task Add(string kind, string where, int expected, bool canonical, Shop fromShop, int sellerOffset = 0)
        {
            await using var cmd = Db.Command(conn, $"""
                SELECT i.seller_id, i.sku FROM item i JOIN seller s ON s.id = i.seller_id
                WHERE s.shop = @shop AND {where} ORDER BY random() LIMIT @n
                """, ("shop", (short)fromShop), ("n", samples), ("re", NormalSku));
            await using var r = await cmd.ExecuteReaderAsync();
            var found = 0;
            while (await r.ReadAsync()) { found++; cases.Add(new Case(kind, r.GetInt32(0) + sellerOffset, r.GetString(1), expected, canonical)); }
            if (found == 0) Console.WriteLine($"  (no items for '{kind}', skipped)");
        }

        const int listed = (short)ItemStatus.Listed;
        await Add("listed", $"i.status = {listed} AND i.sku ~ @re", 200, true, shop);
        await Add("listed odd SKU", $"i.status = {listed} AND i.sku !~ @re", 200, true, shop);
        await Add("sold", $"i.status = {(short)ItemStatus.Sold}", 410, false, shop);
        await Add("expired", $"i.status = {(short)ItemStatus.Expired}", 410, false, shop);
        await Add("delisted", $"i.status = {(short)ItemStatus.Delisted}", 410, false, shop);
        await Add("wrong seller", $"i.status = {listed}", 404, false, shop, sellerOffset: 1_000_000);
        await Add("other shop", $"i.status = {listed}", 404, false, shop == Shop.ZenPlus ? Shop.ZenLuxe : Shop.ZenPlus);
        cases.Add(new Case("unknown SKU", 1, "NOPE-NOPE-0000", 404, false));

        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        var failures = 0;
        Console.WriteLine($"Requesting {cases.Count} URLs from {s.WebUrl}");
        foreach (var c in cases)
        {
            var path = ProductUrl.Path(c.SellerId, c.Sku);
            string result;
            var ok = false;
            try
            {
                using var resp = await http.GetAsync(new Uri(s.WebUrl.TrimEnd('/') + path));
                var status = (int)resp.StatusCode;
                ok = status == c.ExpectedStatus;
                result = status.ToString();
                if (c.CheckCanonical && ok)
                {
                    var html = await resp.Content.ReadAsStringAsync();
                    var m = CanonicalRegex().Match(html);
                    var canonical = m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : null;
                    ok = canonical is not null && Uri.TryCreate(canonical, UriKind.Absolute, out _) && canonical.EndsWith(path, StringComparison.Ordinal);
                    result += ok ? $"  canonical {canonical}" : $"  BAD canonical: {canonical ?? "(missing)"}";
                }
            }
            catch (HttpRequestException e) { result = "error: " + e.Message; }

            if (!ok) failures++;
            Console.WriteLine($"  {(ok ? "OK  " : "FAIL")} {c.Kind,-15} expect {c.ExpectedStatus}  got {result}");
            Console.WriteLine($"       sku \"{c.Sku}\" -> {path}");
        }

        Console.WriteLine(failures == 0 ? "All checks passed." : $"{failures} check(s) failed.");
        return failures == 0 ? 0 : 1;
    }

    [GeneratedRegex("<link rel=\"canonical\" href=\"([^\"]*)\"")]
    private static partial Regex CanonicalRegex();
}
