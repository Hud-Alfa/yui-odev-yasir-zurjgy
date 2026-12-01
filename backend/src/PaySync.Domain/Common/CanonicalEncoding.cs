using System.Buffers.Binary;
using System.Text;

namespace PaySync.Domain.Common;

/// <summary>
/// Joins fields into the input of a MAC. The length in front of each field makes the result
/// unambiguous: ("ab", "c") and ("a", "bc") differ.
/// </summary>
public static class CanonicalEncoding
{
    /// <summary>Each field is its UTF-8 length as a big-endian uint32, then its bytes.</summary>
    public static byte[] Encode(params ReadOnlySpan<string> fields)
    {
        using var output = new MemoryStream();
        Span<byte> length = stackalloc byte[sizeof(uint)];
        foreach (var field in fields)
        {
            var bytes = Encoding.UTF8.GetBytes(field);
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)bytes.Length);
            output.Write(length);
            output.Write(bytes);
        }

        return output.ToArray();
    }

    /// <summary>Lowercase with hyphens.</summary>
    public static string Format(Guid id) => id.ToString("D");
}
