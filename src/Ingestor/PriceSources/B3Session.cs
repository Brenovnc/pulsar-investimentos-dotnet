namespace Ingestor.PriceSources;

/// <summary>B3 regular trading session, Monday to Friday. Holidays are not considered.</summary>
public static class B3Session
{
    // Brazil has had no daylight saving time since 2019, so B3 time is a fixed UTC-3
    // (and the Alpine image does not need time zone data).
    private static readonly TimeSpan B3Offset = TimeSpan.FromHours(-3);

    public static bool IsOpen(DateTimeOffset now, TimeOnly open, TimeOnly close)
    {
        var local = now.ToOffset(B3Offset);
        if (local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) return false;
        var time = TimeOnly.FromTimeSpan(local.TimeOfDay);
        return time >= open && time < close;
    }
}
