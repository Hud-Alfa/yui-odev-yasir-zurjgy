using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PaySync.IntegrationTests;

/// <summary>Builds tokens by hand, so a test can get any single part of one wrong.</summary>
internal static class TestJwt
{
    public const string Issuer = "paysync-api";
    public const string Audience = "paysync-client";

    /// <summary>The signing key of every Api the tests start. Random, so it cannot be mistaken for a default.</summary>
    public static readonly string Key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static Dictionary<string, object> Claims(Guid userId, Guid sessionId)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return new()
        {
            ["iss"] = Issuer,
            ["aud"] = Audience,
            ["sub"] = userId,
            ["sid"] = sessionId,
            ["iat"] = now,
            ["nbf"] = now,
            ["exp"] = now + 600,
        };
    }

    public static string Create(Dictionary<string, object> claims, string algorithm = "HS256", string? key = null)
    {
        var content = $"{Encode(new { alg = algorithm, typ = "JWT" })}.{Encode(claims)}";
        var secret = Convert.FromBase64String(key ?? Key);
        var bytes = Encoding.ASCII.GetBytes(content);
        var signature = algorithm switch
        {
            "HS256" => HMACSHA256.HashData(secret, bytes),
            "HS512" => HMACSHA512.HashData(secret, bytes),
            "none" => [],
            _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
        };
        return $"{content}.{Base64Url.EncodeToString(signature)}";
    }

    public static JsonElement ReadClaims(string token) =>
        JsonSerializer.Deserialize<JsonElement>(Base64Url.DecodeFromChars(token.Split('.')[1]));

    public static string Encode(object value) =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value)));
}
