using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace PaySync.Domain.Common;

/// <summary>
/// Joins fields into the input of a hash or MAC. The length in front of each field makes the result
/// unambiguous: ("ab", "c") and ("a", "bc") differ.
/// </summary>
public static class CanonicalEncoding
{
    private const uint NullLength = 0xFFFFFFFF;

    // Encoding.UTF8 replaces a lone surrogate with U+FFFD, so different texts could get the
    // same hash. This one throws.
    private static readonly UTF8Encoding s_utf8 = new(
        encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Each field is its UTF-8 length as a big-endian uint32, then its bytes. Null is the length
    /// 0xFFFFFFFF without bytes, so it differs from an empty field.
    /// </summary>
    /// <exception cref="EncoderFallbackException">A field is not valid UTF-16.</exception>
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

    /// <summary>Lowercase with hyphens.</summary>
    public static string Format(Guid id) => id.ToString("D");

    /// <summary>Always two decimals. Throws if the amount has more, like <see cref="Money.From"/>.</summary>
    public static string Format(decimal amount) =>
        Money.From(amount).Amount.ToString("F2", CultureInfo.InvariantCulture);
}
