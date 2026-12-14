using ZenShop.Data.Entities;

namespace ZenShop.Seeder.Generation;

public readonly record struct ItemRow(
    int SellerId, string Sku, string Title, decimal Price, ItemStatus Status,
    DateTime ListedAt, DateTime UpdatedAt, DateTime? ClosedAt);
