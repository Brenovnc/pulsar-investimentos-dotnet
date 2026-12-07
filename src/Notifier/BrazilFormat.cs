using System.Globalization;

namespace Notifier;

/// <summary>
/// Brazilian formats without ICU (the Alpine image runs in invariant globalization mode). Brazil has had no daylight
/// saving time since 2019, so Brasília time is a fixed UTC-3.
/// </summary>
public static class BrazilFormat
{
    public static readonly TimeSpan BrasiliaOffset = TimeSpan.FromHours(-3);

    private static readonly NumberFormatInfo Numbers = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = "." };

    public static string Money(decimal value) => "R$ " + value.ToString("N2", Numbers);

    public static string Number(decimal value) => value.ToString("0.##", Numbers);

    public static string Timestamp(DateTimeOffset t) => t.ToOffset(BrasiliaOffset).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public static string ShortTimestamp(DateTimeOffset t) => t.ToOffset(BrasiliaOffset).ToString("dd/MM HH:mm", CultureInfo.InvariantCulture);

    public static string Duration(int seconds) =>
        seconds % 3600 == 0 ? $"{seconds / 3600} h" : seconds % 60 == 0 ? $"{seconds / 60} min" : $"{seconds} s";

    public static string Plural(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
}
