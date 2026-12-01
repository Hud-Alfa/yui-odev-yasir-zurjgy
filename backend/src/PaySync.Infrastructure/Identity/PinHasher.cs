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
        var mac = HMACSHA256.HashData(
            keys.Value.Find(keyId)!,
            CanonicalEncoding.Encode("pin-v1", keyId, CanonicalEncoding.Format(userId), pin));
        return (hasher.HashPassword(null!, Convert.ToBase64String(mac)), keyId);
    }
}
