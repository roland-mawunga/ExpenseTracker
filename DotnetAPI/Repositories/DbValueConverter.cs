using System.Globalization;

namespace DotnetAPI.Repositories;

/// <summary>
/// Conversions between domain values and their SQLite storage format.
/// Used only by repositories; the rest of the app works with decimal and DateTime.
/// </summary>
public static class DbValueConverter
{
    private const string DateFormat = "yyyy-MM-dd";
    private const string UtcTimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    /// <summary>
    /// Rounds to the nearest cent, half away from zero (matching SQLite's ROUND in migration 002).
    /// Throws OverflowException rather than silently wrapping.
    /// </summary>
    public static long ToCents(decimal amount) =>
        checked((long)Math.Round(amount * 100m, MidpointRounding.AwayFromZero));

    public static decimal FromCents(long cents) => cents / 100m;

    public static string ToDbDate(DateTime date) =>
        date.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static DateTime FromDbDate(string value) =>
        DateTime.ParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None);

    /// <summary>
    /// Formats as ISO 8601 UTC with a Z suffix. Local times are converted to UTC;
    /// Unspecified is assumed to already be UTC (the app only produces UtcNow).
    /// </summary>
    public static string ToDbUtcTimestamp(DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Local
            ? value.ToUniversalTime()
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        return utc.ToString(UtcTimestampFormat, CultureInfo.InvariantCulture);
    }

    public static DateTime FromDbUtcTimestamp(string value) =>
        DateTime.ParseExact(value, UtcTimestampFormat, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
}
