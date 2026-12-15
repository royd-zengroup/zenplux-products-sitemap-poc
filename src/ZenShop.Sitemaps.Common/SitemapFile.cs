using System.IO.Compression;
using System.Text;

namespace ZenShop.Sitemaps.Common;

/// <summary>Writes and reads sitemap files, gzip-compressed when the name ends in ".gz".</summary>
public static class SitemapFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string Name(string baseName, bool gzip) => baseName + (gzip ? ".xml.gz" : ".xml");

    /// <summary>
    /// Writes XML as UTF-8 without a BOM. Gzip output is deterministic (.NET writes no timestamp in the gzip header),
    /// so unchanged content gives an identical file and the publisher can tell it hasn't changed.
    /// </summary>
    public static async Task WriteAsync(string xml, string path)
    {
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
        if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
        {
            await using var gz = new GZipStream(file, CompressionLevel.Optimal);
            await gz.WriteAsync(Utf8NoBom.GetBytes(xml));
        }
        else
        {
            await file.WriteAsync(Utf8NoBom.GetBytes(xml));
        }
    }

    public static bool SameContent(string a, string b)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }

    public static Stream OpenRead(string path)
    {
        var file = File.OpenRead(path);
        return path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? new GZipStream(file, CompressionMode.Decompress) : file;
    }
}
