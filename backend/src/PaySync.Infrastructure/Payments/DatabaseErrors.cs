using System.Data.Common;
using Npgsql;

namespace PaySync.Infrastructure.Payments;

/// <summary>COMMIT gönderilmiş olabilir ama sonucu bilinmiyor.</summary>
internal sealed class CommitUnknownException(Exception cause)
    : Exception("The outcome of the commit is unknown.", cause);

internal static class DatabaseErrors
{
    // EF veritabanı hatalarını sarmalar.
    public static PostgresException? FindServerError(this Exception exception) =>
        Causes(exception).OfType<PostgresException>().FirstOrDefault();

    public static bool IsTemporary(this Exception exception) => Causes(exception).Any(e => e
        is CommitUnknownException or OperationCanceledException or TimeoutException
        or DbException { IsTransient: true }
        // Npgsql iptali ve sunucu kapanmasını geçici saymaz.
        or PostgresException { SqlState: ['5', '7', ..] });

    // Mesaj veri alıntılayabilir, türler alıntılamaz.
    public static string DescribeTypes(this Exception exception) =>
        string.Join(" > ", Causes(exception).Select(e => e.GetType().Name));

    private static IEnumerable<Exception> Causes(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }
}
