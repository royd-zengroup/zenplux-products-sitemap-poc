using ZenShop.Data;

namespace ZenShop.Sitemaps.Common;

/// <summary>
/// lastmod handling. Database timestamps are JST wall clock without a zone, and sitemaps write lastmod as +09:00.
/// X.Web.Sitemap and SimpleMvcSitemap.Core format a non-UTC DateTime with the offset of the process's local time zone,
/// and there is no way to pass an explicit offset. So they write +09:00 only when the process runs in JST.
/// On a UTC server the same values would come out as +00:00: every lastmod 9 hours late, with no error.
/// </summary>
public static class SitemapTime
{
    public const string LastmodOffset = "+09:00";

    /// <summary>Stops the job before it writes anything if the process time zone is not JST.</summary>
    public static void RequireJstProcess()
    {
        if (Jst.IsProcessTimeZone) return;
        throw new InvalidOperationException(
            $"This process runs in time zone '{TimeZoneInfo.Local.Id}' (UTC{TimeZoneInfo.Local.BaseUtcOffset:\\+hh\\:mm}), " +
            "but sitemap lastmod must be written in JST (+09:00) and the library uses the process time zone. " +
            "Run the job with TZ=Asia/Tokyo (Linux, macOS, containers) or on a server set to Tokyo Standard Time (Windows). " +
            "'dotnet run' uses the TZ from Properties/launchSettings.json.");
    }

    /// <summary>A JST wall-clock value marked Local, so the library writes it with the (JST) process offset.</summary>
    public static DateTime ForLibrary(DateTime jstWall) => DateTime.SpecifyKind(jstWall, DateTimeKind.Local);
}
