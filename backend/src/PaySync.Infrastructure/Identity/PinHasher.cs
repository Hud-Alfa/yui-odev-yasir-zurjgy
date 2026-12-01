using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using PaySync.Domain.Common;

namespace PaySync.Infrastructure.Identity;

// Yalnızca bir milyon PIN var; yavaş hash tek başına sızmış veritabanında korumaz.
// Altındaki HMAC, veritabanında olmayan bir anahtar ister.
internal sealed class PinHasher(IOptions<PinKeys> keys, IPasswordHasher<User> hasher)
{
    public (string Hash, string KeyId) Hash(Guid userId, string pin)
    {
        var keyId = keys.Value.ActiveId;
        return (hasher.HashPassword(null!, ComputeMac(keys.Value.Find(keyId)!, keyId, userId, pin)), keyId);
    }

    public bool? Verify(Guid userId, string hash, string keyId, string pin) =>
        keys.Value.Find(keyId) is { } key
            ? hasher.VerifyHashedPassword(null!, hash, ComputeMac(key, keyId, userId, pin))
                != PasswordVerificationResult.Failed
            : null;

    private static string ComputeMac(byte[] key, string keyId, Guid userId, string pin) =>
        Convert.ToBase64String(HMACSHA256.HashData(
            key, CanonicalEncoding.Encode("pin-v1", keyId, CanonicalEncoding.Format(userId), pin)));
}
