using System.Diagnostics;

namespace ZenShop.Sitemaps.Common;

/// <summary>Wall time, peak memory and output size of a generator run, printed in the same format for every tool.</summary>
public sealed class RunStats
{
    private readonly Stopwatch _sw = Stopwatch.StartNew();
    public TimeSpan Elapsed => _sw.Elapsed;

    public void Print(string tool, string folder, long urls)
    {
        _sw.Stop();
        var files = Directory.GetFiles(folder).Where(f => Path.GetFileName(f) != SitemapPaths.IndexFileName).ToArray();
        var bytes = files.Sum(f => new FileInfo(f).Length);
        using var p = Process.GetCurrentProcess();
        Console.WriteLine($"{tool}: {urls:N0} URLs in {files.Length} sitemap files + index ({bytes / 1024.0 / 1024:N1} MB) in {_sw.Elapsed.TotalSeconds:F1}s, " +
                          $"peak working set {p.PeakWorkingSet64 / 1024.0 / 1024:N0} MB, managed heap now {GC.GetTotalMemory(false) / 1024.0 / 1024:N0} MB");
        Console.WriteLine($"  output: {folder}");
    }
}
