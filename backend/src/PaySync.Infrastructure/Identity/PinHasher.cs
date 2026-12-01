using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using PaySync.Domain.Common;

namespace PaySync.Infrastructure.Identity;

/// <summary>
/// There are only a million PINs, so a slow hash alone would not protect them in a leaked
/// database. The HMAC under it needs a key that is not in the database.
/// </summary>
internal sealed class PinHasher(IOptions<PinKeys> keys, IPasswordHasher<User> hasher)
{
    public (string Hash, string KeyId) Hash(Guid userId, string pin)
    {
        var keyId = keys.Value.ActiveId;
        return (hasher.HashPassword(null!, ComputeMac(keys.Value.Find(keyId)!, keyId, userId, pin)), keyId);
    }

    /// <summary>Slow, but returns null at once if the key of the stored PIN is not configured.</summary>
    public bool? Verify(Guid userId, string hash, string keyId, string pin) =>
        keys.Value.Find(keyId) is { } key
            ? hasher.VerifyHashedPassword(null!, hash, ComputeMac(key, keyId, userId, pin))
                != PasswordVerificationResult.Failed
            : null;

    private static string ComputeMac(byte[] key, string keyId, Guid userId, string pin) =>
        Convert.ToBase64String(HMACSHA256.HashData(
            key, CanonicalEncoding.Encode("pin-v1", keyId, CanonicalEncoding.Format(userId), pin)));
}
