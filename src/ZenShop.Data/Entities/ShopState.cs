namespace ZenShop.Data.Entities;

/// <summary>
/// Bookkeeping for the seeder, one row per shop: the simulated clock moved forward by
/// <c>simulate-day</c>, and the next number fed to the SKU generator so new SKUs never collide.
/// </summary>
public class ShopState
{
    public Shop Shop { get; set; }
    /// <summary>JST wall clock (no zone).</summary>
    public DateTime SimulatedNow { get; set; }
    public long NextSkuNumber { get; set; }
    public int SimulatedDays { get; set; }
}
