using Microsoft.EntityFrameworkCore;

namespace PaySync.Infrastructure.Persistence;

internal static class DatabaseClock
{
    public static DateTimeOffset GetDatabaseNow(this TimeProvider time) =>
        Truncate(time.GetUtcNow(), TimeSpan.TicksPerMicrosecond);

    /// <summary>Veritabanı sunucusunun saati; now() kilit beklemesinden önceki transaction başlangıcı olurdu.</summary>
    public static async Task<DateTimeOffset> GetDatabaseClockAsync(this PaySyncDbContext db, CancellationToken ct) =>
        (await db.Database.SqlQuery<DateTimeOffset>($"SELECT clock_timestamp() AS \"Value\"").ToListAsync(ct)).Single();

    public static DateTimeOffset TruncateToSeconds(this DateTimeOffset value) =>
        Truncate(value, TimeSpan.TicksPerSecond);

    private static DateTimeOffset Truncate(DateTimeOffset value, long ticks) => value.AddTicks(-(value.Ticks % ticks));
}
