using ZenShop.Data.Entities;

namespace ZenShop.Sitemaps.Common;

/// <summary>
/// Generators write into a fresh staging folder; <see cref="Publish"/> then swaps it in, so readers never see
/// a half-written set and files left over from a larger previous run disappear.
/// </summary>
public sealed class SitemapPublisher
{
    private readonly string _final;

    public SitemapPublisher(string outputRoot, Shop shop)
    {
        _final = SitemapPaths.ShopFolder(outputRoot, shop);
        StagingFolder = Path.Combine(outputRoot, $".{shop.Slug()}-staging-{Environment.ProcessId}");
        if (Directory.Exists(StagingFolder)) Directory.Delete(StagingFolder, recursive: true);
        Directory.CreateDirectory(StagingFolder);
    }

    public string StagingFolder { get; }
    public string FinalFolder => _final;

    /// <summary>
    /// Replaces the live folder with the staging folder. Two renames on the same volume: the gap where neither
    /// exists is microseconds, which is fine here; production would switch a symlink or upload to storage instead.
    /// </summary>
    public void Publish()
    {
        var old = _final + $".old-{Environment.ProcessId}";
        if (Directory.Exists(_final)) Directory.Move(_final, old);
        Directory.Move(StagingFolder, _final);
        if (Directory.Exists(old)) Directory.Delete(old, recursive: true);
    }

    public void Abandon()
    {
        if (Directory.Exists(StagingFolder)) Directory.Delete(StagingFolder, recursive: true);
    }
}
