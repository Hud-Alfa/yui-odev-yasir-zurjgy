using Microsoft.EntityFrameworkCore;

namespace PaySync.Infrastructure.Persistence;

internal static class DatabaseClock
{
    /// <summary>Now, cut to the microseconds PostgreSQL stores.</summary>
    public static DateTimeOffset GetDatabaseNow(this TimeProvider time) =>
        Truncate(time.GetUtcNow(), TimeSpan.TicksPerMicrosecond);

    /// <summary>
    /// The clock of the database server. now() would be the start of the transaction, which is
    /// before any wait for a lock.
    /// </summary>
    public static async Task<DateTimeOffset> GetDatabaseClockAsync(this PaySyncDbContext db, CancellationToken ct) =>
        (await db.Database.SqlQuery<DateTimeOffset>($"SELECT clock_timestamp() AS \"Value\"").ToListAsync(ct)).Single();

    public static DateTimeOffset TruncateToSeconds(this DateTimeOffset value) =>
        Truncate(value, TimeSpan.TicksPerSecond);

    private static DateTimeOffset Truncate(DateTimeOffset value, long ticks) => value.AddTicks(-(value.Ticks % ticks));
}
