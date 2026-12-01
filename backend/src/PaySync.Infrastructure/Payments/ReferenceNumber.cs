using System.Security.Cryptography;

namespace PaySync.Infrastructure.Payments;

internal static class ReferenceNumber
{
    /// <summary>Çakışmada denenen numara sayısı.</summary>
    public const int MaxAttempts = 3;

    // Crockford Base32: I, L, O ve U yok.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly TimeZoneInfo s_istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    public static string Create(DateTimeOffset now) => FormattableString.Invariant(
        $"TRX-{TimeZoneInfo.ConvertTime(now, s_istanbul):yyyyMMdd}-{RandomNumberGenerator.GetString(Alphabet, 12)}");
}
