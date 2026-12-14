namespace ZenShop.Seeder.Generation;

/// <summary>Picks sellers with a Zipf-like skew: a few big sellers, many small ones.</summary>
public sealed class SellerPicker
{
    private readonly int[] _sellerIdsByRank;
    private readonly double[] _cdf;

    public SellerPicker(int firstSellerId, int sellerCount, double skew, Random rng)
    {
        // Shuffle which seller IDs are the big ones, so size doesn't follow ID order.
        _sellerIdsByRank = Enumerable.Range(firstSellerId, sellerCount).ToArray();
        rng.Shuffle(_sellerIdsByRank);

        _cdf = new double[sellerCount];
        double sum = 0;
        for (var k = 0; k < sellerCount; k++) _cdf[k] = sum += 1.0 / Math.Pow(k + 1, skew);
        for (var k = 0; k < sellerCount; k++) _cdf[k] /= sum;
    }

    public int Pick(Random rng)
    {
        var i = Array.BinarySearch(_cdf, rng.NextDouble());
        if (i < 0) i = ~i;
        return _sellerIdsByRank[Math.Min(i, _sellerIdsByRank.Length - 1)];
    }
}
