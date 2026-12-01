using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PaySync.IntegrationTests;

/// <summary>The HMAC keys of every Api the tests start, under the ID k1.</summary>
internal static class TestKeys
{
    public static readonly string Code = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    public static readonly string Pin = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>Uses no product code, so it checks the documented format.</summary>
    public static byte[] ComputeMac(string key, params string[] fields)
    {
        using var mac = IncrementalHash.CreateHMAC(HashAlgorithmName.SHA256, Convert.FromBase64String(key));
        var length = new byte[4];
        foreach (var field in fields)
        {
            BinaryPrimitives.WriteInt32BigEndian(length, Encoding.UTF8.GetByteCount(field));
            mac.AppendData(length);
            mac.AppendData(Encoding.UTF8.GetBytes(field));
        }

        return mac.GetHashAndReset();
    }
}
