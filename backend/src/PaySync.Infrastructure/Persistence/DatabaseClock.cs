namespace PaySync.Infrastructure.Persistence;

internal static class DatabaseClock
{
    /// <summary>Now, cut to the microseconds PostgreSQL stores.</summary>
    public static DateTimeOffset GetDatabaseNow(this TimeProvider time) =>
        Truncate(time.GetUtcNow(), TimeSpan.TicksPerMicrosecond);

    public static DateTimeOffset TruncateToSeconds(this DateTimeOffset value) =>
        Truncate(value, TimeSpan.TicksPerSecond);

    private static DateTimeOffset Truncate(DateTimeOffset value, long ticks) => value.AddTicks(-(value.Ticks % ticks));
}
