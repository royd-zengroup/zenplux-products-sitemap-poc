using System.Globalization;

namespace ZenShop.Data;

/// <summary>
/// Company convention: every timestamp is Japan Standard Time (UTC+09:00), including ones stored or written
/// without an offset. In the database, timestamps are JST wall-clock values in <c>timestamp without time zone</c>
/// columns, read and written as <see cref="DateTimeKind.Unspecified"/>.
/// JST has had no daylight saving time since 1951, so a fixed +09:00 offset is exact and needs no time zone database.
/// </summary>
public static class Jst
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(9);

    /// <summary>Current JST wall-clock time (Kind Unspecified).</summary>
    public static DateTime Now() => Wall(DateTime.UtcNow + Offset);

    /// <summary>Today 00:00 JST (Kind Unspecified).</summary>
    public static DateTime Today() => Now().Date;

    /// <summary>A JST wall-clock value as an exact point in time.</summary>
    public static DateTimeOffset ToOffset(DateTime jstWall) => new(Wall(jstWall), Offset);

    /// <summary>A JST wall-clock value as UTC (Kind Utc).</summary>
    public static DateTime ToUtc(DateTime jstWall) => DateTime.SpecifyKind(Wall(jstWall) - Offset, DateTimeKind.Utc);

    /// <summary>
    /// Parses a timestamp as JST wall clock. A value with an offset ("Z", "+00:00") is converted to JST;
    /// a value without one is taken as JST, per company convention.
    /// </summary>
    public static DateTime Parse(string value)
    {
        var dto = DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces);
        return HasOffset(value) ? Wall(dto.UtcDateTime + Offset) : Wall(dto.DateTime);
    }

    /// <summary>True if an ISO 8601 / W3C timestamp carries a zone designator.</summary>
    public static bool HasOffset(string value)
    {
        var v = value.Trim();
        if (v.EndsWith('Z') || v.EndsWith('z')) return true;
        var t = v.IndexOf('T');
        return t >= 0 && (v.IndexOf('+', t) >= 0 || v.IndexOf('-', t) >= 0);
    }

    /// <summary>"2026-12-15 09:30 JST".</summary>
    public static string Format(DateTime jstWall) => jstWall.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " JST";

    /// <summary>
    /// True if this process's local time zone is JST. Libraries that format DateTime with the machine's
    /// offset (such as X.Web.Sitemap) only write +09:00 when this holds.
    /// </summary>
    public static bool IsProcessTimeZone =>
        TimeZoneInfo.Local.GetUtcOffset(DateTime.UtcNow) == Offset && TimeZoneInfo.Local.BaseUtcOffset == Offset;

    private static DateTime Wall(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
}
