using System.Text;
using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Generation;

/// <summary>
/// Turns (shop, sequence number) into a unique, random-looking SKU such as <c>AB12-XK9-0031</c>.
/// The mapping is a bijection on 48 bits, so SKUs never collide and no uniqueness check is needed.
/// "Odd" SKUs keep the same alphanumeric core and only swap separators or add a suffix, so they stay unique too.
/// </summary>
public static class SkuGenerator
{
    private const string Base36 = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const ulong Mask48 = (1UL << 48) - 1;
    private const int ShopShift = 44; // up to 2^44 SKUs per shop

    // Characters that need escaping in URLs (and some in XML). '%' followed by letters/digits
    // also catches double-decoding bugs, e.g. "AB12%2FXK9".
    private static readonly string[] OddSeparators = [" ", "&", "#", "/", "+", "%", "?", "'"];
    private static readonly string[] JapaneseSuffixes = ["限定", "新品", "中古", "トップス", "ｻｲｽﾞM"];

    public static string Normal(Shop shop, long number)
    {
        var v = Permute(((ulong)(short)shop << ShopShift) | (ulong)number);
        Span<char> s = stackalloc char[13];
        for (var i = 12; i >= 9; i--) { s[i] = (char)('0' + (int)(v % 10)); v /= 10; }
        s[8] = '-';
        for (var i = 7; i >= 5; i--) { s[i] = Base36[(int)(v % 36)]; v /= 36; }
        s[4] = '-';
        for (var i = 3; i >= 0; i--) { s[i] = Base36[(int)(v % 36)]; v /= 36; }
        return new string(s);
    }

    public static string Odd(Shop shop, long number, Random rng)
    {
        var sku = Normal(shop, number);
        switch (rng.Next(4))
        {
            case 0: // one odd separator
                return sku[..4] + Pick(rng, OddSeparators) + sku[5..];
            case 1: // two odd separators
                return sku[..4] + Pick(rng, OddSeparators) + sku[5..8] + Pick(rng, OddSeparators) + sku[9..];
            case 2: // Japanese suffix
                return sku + "-" + Pick(rng, JapaneseSuffixes);
            default: // Japanese suffix and an odd separator
                return sku[..4] + Pick(rng, OddSeparators) + sku[5..] + " " + Pick(rng, JapaneseSuffixes);
        }
    }

    public static bool IsNormal(string sku) =>
        sku.Length == 13 && sku[4] == '-' && sku[8] == '-' && sku.All(c => c == '-' || char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c));

    private static string Pick(Random rng, string[] values) => values[rng.Next(values.Length)];

    // Invertible mixing on 48 bits: multiply by odd constants and xor-shift.
    private static ulong Permute(ulong x)
    {
        x &= Mask48;
        x = (x * 0x9E3779B97F4BUL) & Mask48;
        x ^= x >> 23;
        x = (x * 0xBF58476D1CE5UL) & Mask48;
        x ^= x >> 21;
        x = (x * 0x94D049BB1331UL) & Mask48;
        x ^= x >> 25;
        return x;
    }
}
