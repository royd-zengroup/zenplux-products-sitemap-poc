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

    /// <summary>What a crawler would have to download again after this publish.</summary>
    public sealed record Changes(List<string> Added, List<string> Changed, List<string> Unchanged, List<string> Removed, long ChangedBytes, long TotalBytes)
    {
        public void Print()
        {
            var total = Added.Count + Changed.Count + Unchanged.Count;
            Console.WriteLine($"  compared with the previous run: {Added.Count} added, {Changed.Count} changed, {Unchanged.Count} unchanged, {Removed.Count} removed " +
                              $"→ {Added.Count + Changed.Count} of {total} files to re-download, {ChangedBytes / 1024.0 / 1024:N1} of {TotalBytes / 1024.0 / 1024:N1} MB");
            foreach (var (label, names) in new[] { ("added", Added), ("changed", Changed), ("removed", Removed) })
                if (names.Count > 0) Console.WriteLine($"    {label}: {Summarize(names)}");
        }

        private static string Summarize(List<string> names) =>
            names.Count <= 8 ? string.Join(", ", names) : string.Join(", ", names.Take(6)) + $", ... ({names.Count - 6} more)";
    }

    /// <summary>Compares the staged files with the live ones, byte for byte. Call before <see cref="Publish"/>.</summary>
    public Changes CompareWithLive()
    {
        List<string> added = [], changed = [], unchanged = [], removed = [];
        long changedBytes = 0, totalBytes = 0;
        foreach (var staged in Directory.GetFiles(StagingFolder).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(staged);
            var live = Path.Combine(_final, name);
            var size = new FileInfo(staged).Length;
            totalBytes += size;
            if (!File.Exists(live)) { added.Add(name); changedBytes += size; }
            else if (SameContent(staged, live)) unchanged.Add(name);
            else { changed.Add(name); changedBytes += size; }
        }
        if (Directory.Exists(_final))
            foreach (var live in Directory.GetFiles(_final).Order(StringComparer.Ordinal))
                if (!File.Exists(Path.Combine(StagingFolder, Path.GetFileName(live)))) removed.Add(Path.GetFileName(live));
        return new Changes(added, changed, unchanged, removed, changedBytes, totalBytes);
    }

    /// <summary>
    /// Replaces the live folder with the staging folder. Two renames on the same volume: the gap where neither
    /// exists is microseconds, which is fine for a local proof of concept.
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

    private static bool SameContent(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }
}
