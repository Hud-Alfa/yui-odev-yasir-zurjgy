using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace PaySync.Domain.Common;

// Hash veya MAC girdisi için alanları birleştirir. Her alanın önündeki uzunluk sonucu tek anlamlı
// yapar: ("ab", "c") ile ("a", "bc") farklıdır.
public static class CanonicalEncoding
{
    private const uint NullLength = 0xFFFFFFFF;

    // Encoding.UTF8, eşi olmayan surrogate'i U+FFFD yapar; farklı metinler aynı
    // hash'i alabilirdi. Bu encoding hata fırlatır.
    private static readonly UTF8Encoding s_utf8 = new(
        encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    // Her alan: big-endian uint32 UTF-8 uzunluğu, sonra baytlar. Null, baytsız 0xFFFFFFFF uzunluğudur;
    // boş alandan farklıdır. Geçersiz UTF-16 EncoderFallbackException fırlatır.
    public static byte[] Encode(params ReadOnlySpan<string?> fields)
    {
        using var output = new MemoryStream();
        Span<byte> length = stackalloc byte[sizeof(uint)];
        foreach (var field in fields)
        {
            if (field is null)
            {
                BinaryPrimitives.WriteUInt32BigEndian(length, NullLength);
                output.Write(length);
                continue;
            }

            var bytes = s_utf8.GetBytes(field);
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)bytes.Length);
            output.Write(length);
            output.Write(bytes);
        }

        return output.ToArray();
    }

    public static string Format(Guid id) => id.ToString("D");

    public static string Format(decimal amount) =>
        Money.From(amount).Amount.ToString("F2", CultureInfo.InvariantCulture);
}
