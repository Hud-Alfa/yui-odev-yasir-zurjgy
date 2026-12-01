using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace PaySync.Infrastructure.Payments;

internal static partial class ReferenceNumber
{
    /// <summary>Çakışmada denenen numara sayısı.</summary>
    public const int MaxAttempts = 3;

    // Crockford Base32: I, L, O ve U yok.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    private static readonly TimeZoneInfo s_istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    public static string Create(DateTimeOffset now) => FormattableString.Invariant(
        $"TRX-{TimeZoneInfo.ConvertTime(now, s_istanbul):yyyyMMdd}-{RandomNumberGenerator.GetString(Alphabet, 12)}");

    public static bool IsValid(string text) => Format().IsMatch(text);

    [GeneratedRegex(@"\ATRX-[0-9]{8}-[0-9A-HJKMNP-TV-Z]{12}\z")]
    private static partial Regex Format();
}
