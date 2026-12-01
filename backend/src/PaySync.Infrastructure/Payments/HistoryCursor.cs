using System.Buffers;
using System.Buffers.Binary;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using PaySync.Application.Payments;
using PaySync.Domain.Common;
using PaySync.Domain.Payments;

namespace PaySync.Infrastructure.Payments;

// Sürüm (1 bayt), bağlamın SHA-256 özeti (32), sıralama değeri (8, UTC tick veya kuruş), id (16).
// İmzasızdır: yalnızca konum taşır, yetki her istekte ayrıca kontrol edilir.
internal sealed record HistoryCursor(ulong Value, Guid Id)
{
    private const byte Version = 1;
    private const int ValueStart = 1 + SHA256.HashSizeInBytes;
    private const int IdStart = ValueStart + sizeof(ulong);
    private const int Size = IdStart + 16;

    // Size 3'e bölünür: Base64Url metni dolgusuz ve tek biçimlidir.
    private const int TextLength = Size / 3 * 4;

    public DateTimeOffset CreatedAt => new((long)Value, TimeSpan.Zero);

    public decimal Amount => Value / 100m;

    public static string Encode(Transaction last, Guid accountId, HistoryFilter filter)
    {
        Span<byte> bytes = stackalloc byte[Size];
        bytes[0] = Version;
        HashContext(accountId, filter).CopyTo(bytes[1..]);
        // ulong, çünkü en büyük tutarın kuruşu long'a sığmaz.
        BinaryPrimitives.WriteUInt64BigEndian(
            bytes[ValueStart..], filter.ByAmount ? (ulong)(last.Amount * 100) : (ulong)last.CreatedAt.UtcTicks);
        last.Id.TryWriteBytes(bytes[IdStart..], bigEndian: true, out _);
        return Base64Url.EncodeToString(bytes);
    }

    public static bool TryDecode(
        string text, Guid accountId, HistoryFilter filter, [NotNullWhen(true)] out HistoryCursor? cursor)
    {
        cursor = null;
        Span<byte> bytes = stackalloc byte[Size];
        // Çözücü boşluk ve dolguyu kabul eder; iki uzunluk birlikte bunları eler.
        if (text.Length != TextLength
            || Base64Url.DecodeFromChars(text, bytes, out _, out var written) != OperationStatus.Done
            || written != Size
            || bytes[0] != Version
            || !bytes[1..ValueStart].SequenceEqual(HashContext(accountId, filter)))
        {
            return false;
        }

        var value = BinaryPrimitives.ReadUInt64BigEndian(bytes[ValueStart..]);
        var valid = filter.ByAmount
            ? value is > 0 and <= (ulong)(Money.MaxAbsoluteValue * 100)
            : value <= (ulong)DateTimeOffset.MaxValue.UtcTicks && value % TimeSpan.TicksPerMicrosecond == 0;
        if (valid)
        {
            cursor = new HistoryCursor(value, new Guid(bytes[IdStart..], bigEndian: true));
        }

        return valid;
    }

    private static byte[] HashContext(Guid accountId, HistoryFilter filter) =>
        SHA256.HashData(CanonicalEncoding.Encode(
            CanonicalEncoding.Format(accountId),
            filter.From?.UtcTicks.ToString(CultureInfo.InvariantCulture),
            filter.To?.UtcTicks.ToString(CultureInfo.InvariantCulture),
            filter.Type?.ToString(),
            filter.MinAmount is { } min ? CanonicalEncoding.Format(min) : null,
            filter.MaxAmount is { } max ? CanonicalEncoding.Format(max) : null,
            filter.ByAmount ? "amount" : "createdAt",
            filter.Ascending ? "asc" : "desc"));
}
