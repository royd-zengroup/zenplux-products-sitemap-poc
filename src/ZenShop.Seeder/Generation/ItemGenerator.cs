using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Generation;

/// <summary>Generates item rows for the initial seed and for new listings in simulate-day.</summary>
public sealed class ItemGenerator(Shop shop, Random rng, SellerPicker sellers, double oddSkuRate)
{
    public long OddSkus { get; private set; }

    /// <summary>A new Listed item.</summary>
    public ItemRow NewListed(long skuNumber, DateTime listedAt)
    {
        var sku = NextSku(skuNumber);
        return new ItemRow(sellers.Pick(rng), sku, TitleGenerator.For(shop, skuNumber), NextPrice(), ItemStatus.Listed, listedAt, listedAt, null);
    }

    /// <summary>Price: log-normal, median about 35, clamped to 1..20,000; larger prices end in .99 or .00.</summary>
    public decimal NextPrice()
    {
        var gaussian = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        var p = Math.Clamp(Math.Exp(3.55 + 1.1 * gaussian), 1, 20_000);
        if (p < 10) return Math.Round((decimal)p, 2);
        return rng.Next(3) == 0 ? Math.Round((decimal)p) : Math.Round((decimal)p) - 0.01m;
    }

    private string NextSku(long number)
    {
        if (oddSkuRate > 0 && rng.NextDouble() < oddSkuRate)
        {
            OddSkus++;
            return SkuGenerator.Odd(shop, number, rng);
        }
        return SkuGenerator.Normal(shop, number);
    }
}

/// <summary>
/// Spreads ListedAt over the last <c>Days</c> days, weighted toward recent days, in ascending order
/// (so Item.Id follows listing time, as in the real system), and assigns statuses so that:
/// Expired items are all older than ExpireAfterDays; most old items are closed; the overall mix matches StatusMix.
/// </summary>
public sealed class SeedItemPlanner
{
    private readonly SeedSettings _s;
    private readonly DateTime _now;
    private readonly long _total;
    private readonly double _pExpiredOld, _pSoldDelistedOld, _pSoldDelistedYoung, _soldShare;

    public SeedItemPlanner(SeedSettings s, DateTime now, long total)
    {
        _s = s; _now = now; _total = total;
        var mix = s.StatusMix;
        var sum = mix.Listed + mix.Sold + mix.Expired + mix.Delisted;
        double sold = mix.Sold / sum, expired = mix.Expired / sum, delisted = mix.Delisted / sum;

        // Share of items older than ExpireAfterDays, given age = Days * w^bias with w uniform.
        var oldShare = 1 - Math.Pow((double)s.ExpireAfterDays / s.Days, 1 / s.RecentBias);
        _pExpiredOld = oldShare > 0 ? Math.Min(1, expired / oldShare) : 0;
        _pSoldDelistedOld = Math.Max(0, s.ClosedShareOfOldItems - _pExpiredOld);
        var remaining = Math.Max(0, sold + delisted - oldShare * _pSoldDelistedOld);
        _pSoldDelistedYoung = oldShare < 1 ? Math.Min(1, remaining / (1 - oldShare)) : 0;
        _soldShare = sold + delisted > 0 ? sold / (sold + delisted) : 1;
    }

    public ItemRow Plan(ItemGenerator gen, long index, Random rng)
    {
        // Stratified sample so ListedAt increases with index.
        var u = (index + rng.NextDouble()) / _total;            // 0..1, oldest first
        var ageDays = _s.Days * Math.Pow(1 - u, _s.RecentBias); // recent-weighted
        var listedAt = _now - TimeSpan.FromDays(ageDays);
        var row = gen.NewListed(index, listedAt);

        var age = _now - listedAt;
        var expireAfter = TimeSpan.FromDays(_s.ExpireAfterDays);
        var isOld = age > expireAfter;
        var r = rng.NextDouble();

        if (isOld && r < _pExpiredOld)
        {
            var closed = listedAt + expireAfter;
            return row with { Status = ItemStatus.Expired, ClosedAt = closed, UpdatedAt = closed };
        }

        var pSoldDelisted = isOld ? _pSoldDelistedOld : _pSoldDelistedYoung;
        if (r < (isOld ? _pExpiredOld : 0) + pSoldDelisted)
        {
            var status = rng.NextDouble() < _soldShare ? ItemStatus.Sold : ItemStatus.Delisted;
            var openFor = age < expireAfter ? age : expireAfter;
            var closed = listedAt + openFor * rng.NextDouble();
            return row with { Status = status, ClosedAt = closed, UpdatedAt = closed };
        }

        if (rng.NextDouble() < _s.PriceChangeRate)
            return row with { UpdatedAt = listedAt + age * rng.NextDouble() };

        return row;
    }
}
