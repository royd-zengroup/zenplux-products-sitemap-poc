namespace ZenShop.Data.Entities;

/// <summary>
/// A product photo. Position 0 is the main image, the one sitemaps list.
/// <see cref="Path"/> is relative to the image host and has no size suffix: <c>{sellerId}/1-0264566/{uuid}</c>;
/// the sized file is <c>{Path}-large.jpg</c>.
/// </summary>
public class ItemImage
{
    public long ItemId { get; set; }
    public short Position { get; set; }
    public required string Path { get; set; }
}
