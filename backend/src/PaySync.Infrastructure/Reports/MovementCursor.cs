using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using PaySync.Application.Reports;
using PaySync.Domain.Common;

namespace PaySync.Infrastructure.Reports;

// Biçim sürümü (1 bayt), rapor türü (1), bağlamın SHA-256 özeti (32), son accountVersion (8).
// İmzasızdır: yalnızca konum taşır, yetki her istekte ayrıca kontrol edilir.
internal static class MovementCursor
{
    private const byte Version = 1;
    private const byte AccountMovements = 1;
    private const int HashStart = 2;
    private const int ValueStart = HashStart + SHA256.HashSizeInBytes;
    private const int Size = ValueStart + sizeof(long);

    // Size 3'e bölünür: Base64Url metni dolgusuz ve tek biçimlidir.
    private const int TextLength = Size / 3 * 4;

    public static string Encode(long accountVersion, Guid accountId, ReportRange range)
    {
        Span<byte> bytes = stackalloc byte[Size];
        bytes[0] = Version;
        bytes[1] = AccountMovements;
        HashContext(accountId, range).CopyTo(bytes[HashStart..]);
        BinaryPrimitives.WriteInt64BigEndian(bytes[ValueStart..], accountVersion);
        return Base64Url.EncodeToString(bytes);
    }

    public static bool TryDecode(string text, Guid accountId, ReportRange range, out long accountVersion)
    {
        accountVersion = 0;
        Span<byte> bytes = stackalloc byte[Size];
        // Çözücü boşluk ve dolguyu kabul eder; iki uzunluk birlikte bunları eler.
        if (text.Length != TextLength
            || Base64Url.DecodeFromChars(text, bytes, out _, out var written) != OperationStatus.Done
            || written != Size
            || bytes[0] != Version
            || bytes[1] != AccountMovements
            || !bytes[HashStart..ValueStart].SequenceEqual(HashContext(accountId, range)))
        {
            return false;
        }

        accountVersion = BinaryPrimitives.ReadInt64BigEndian(bytes[ValueStart..]);
        return accountVersion > 0;
    }

    private static byte[] HashContext(Guid accountId, ReportRange range) =>
        SHA256.HashData(CanonicalEncoding.Encode(
            CanonicalEncoding.Format(accountId),
            range.From.ToString("O", CultureInfo.InvariantCulture),
            range.To.ToString("O", CultureInfo.InvariantCulture)));
}
