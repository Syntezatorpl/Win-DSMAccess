using System.Globalization;

namespace DsmAccess.WinForms;

/// <summary>Number and unit formatting. Missing values are an em dash, never a zero.</summary>
internal static class Formatters
{
    public const string Dash = "—";

    private static readonly string[] DecimalUnits = ["B", "kB", "MB", "GB", "TB", "PB"];
    private static readonly string[] BinaryUnits = ["B", "KiB", "MiB", "GiB", "TiB", "PiB"];

    /// <summary>Decimal (SI) units (1 kB = 1000 B), as used for disk and package sizes; MB/GB/TB here always mean powers of 1000.</summary>
    public static string DecimalBytes(long? bytes) => Scale(bytes, 1000, DecimalUnits);

    /// <summary>Binary (IEC) units (1 KiB = 1024 B), as used for memory, throughput and file sizes; never the ambiguous KB/MB/GB.</summary>
    public static string BinaryBytes(long? bytes) => Scale(bytes, 1024, BinaryUnits);

    /// <summary>A decimal size with its exact byte count for detail texts that show a rounded cell: "1,5 MB (1 500 000 B)".</summary>
    public static string DecimalBytesExact(long? bytes) =>
        bytes is null or < 0 ? Dash : bytes < 1000 ? DecimalBytes(bytes) : DecimalBytes(bytes) + " (" + bytes.Value.ToString("N0", CultureInfo.CurrentCulture) + " B)";

    public static string BinaryRate(long? bytesPerSecond) => bytesPerSecond is null or < 0 ? Dash : BinaryBytes(bytesPerSecond) + "/s";

    public static string MegabytesDecimal(long? megabytes) => megabytes is null or < 0 ? Dash : DecimalBytes(checked(megabytes.Value * 1_000_000));

    private static string Scale(long? bytes, int step, string[] units)
    {
        if (bytes is null or < 0)
        {
            return Dash;
        }

        double value = bytes.Value;
        var unit = 0;
        while (value >= step && unit < units.Length - 1)
        {
            value /= step;
            unit++;
        }

        return unit == 0
            ? string.Create(CultureInfo.CurrentCulture, $"{value:0} {units[unit]}")
            : string.Create(CultureInfo.CurrentCulture, $"{value:0.#} {units[unit]}");
    }

    public static string Percent(long? value) => value is null ? Dash : string.Create(CultureInfo.CurrentCulture, $"{value} %");

    public static string Percent(double? value, int decimals = 0) =>
        value is null ? Dash : value.Value.ToString("F" + decimals, CultureInfo.CurrentCulture) + " %";

    public static string Number(long? value) => value is null ? Dash : value.Value.ToString(CultureInfo.CurrentCulture);

    public static string Celsius(long? value) => value is null ? Dash : string.Create(CultureInfo.CurrentCulture, $"{value} °C");

    /// <summary>A point in time in the local zone with the UTC offset in words, so a date copied from a detail text is unambiguous: "piątek, 21 listopada 2026 11:22:33 (UTC+01:00)".</summary>
    public static string DateWithZone(DateTimeOffset value)
    {
        var local = value.ToLocalTime();
        var offset = local.Offset;
        return local.ToString("F", Strings.DateNamesCulture) + " (UTC" + (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture) + ")";
    }

    // Month and weekday names follow the interface language (Strings.DateNamesCulture).
    public static string Date(DateTime? value) => value is null ? Dash : value.Value.ToString("d MMM yyyy, HH:mm:ss", Strings.DateNamesCulture);

    public static string DateShort(DateTime? value) => value is null ? Dash : value.Value.ToString("d MMM yyyy, HH:mm", Strings.DateNamesCulture);

    /// <summary>"1 h 2 min 3 s" style narrow duration.</summary>
    public static string Duration(double? seconds)
    {
        if (seconds is null or < 0)
        {
            return Dash;
        }

        var total = (long)seconds.Value;
        var h = total / 3600;
        var m = total % 3600 / 60;
        var s = total % 60;
        return h > 0 ? $"{h} h {m} min {s} s" : m > 0 ? $"{m} min {s} s" : $"{s} s";
    }

    public static string Uptime(long? seconds)
    {
        if (seconds is null or < 0)
        {
            return Dash;
        }

        var days = seconds.Value / 86400;
        var hours = seconds.Value % 86400 / 3600;
        var minutes = seconds.Value % 3600 / 60;
        return days > 0 ? Strings.SysUptimeDays(days, hours, minutes) : hours > 0 ? Strings.SysUptimeHours(hours, minutes) : Strings.SysUptimeMinutes(minutes);
    }


    /// <summary>Compact count such as "1,2 k", "12 M" or "3 B"; missing values are a dash.</summary>
    public static string Compact(long? value)
    {
        if (value is null or < 0)
        {
            return Dash;
        }

        double v = value.Value;
        string[] suffixes = ["", " k", " M", " B", " T"];
        var i = 0;
        while (v >= 1000 && i < suffixes.Length - 1)
        {
            v /= 1000;
            i++;
        }

        return i == 0 ? v.ToString("0", CultureInfo.CurrentCulture) : v.ToString("0.#", CultureInfo.CurrentCulture) + suffixes[i];
    }
    public static string OrDash(string? text) => string.IsNullOrWhiteSpace(text) ? Dash : text;

    public static string Dec(double? value, int decimals) => value is null ? Dash : value.Value.ToString("F" + decimals, CultureInfo.CurrentCulture);
}
