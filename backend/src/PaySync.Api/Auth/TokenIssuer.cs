using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PaySync.Application.Auth;

namespace PaySync.Api.Auth;

public sealed class TokenIssuer(IOptions<JwtOptions> options)
{
    private readonly SigningCredentials _credentials = new(options.Value.CreateKey(), SecurityAlgorithms.HmacSha256);

    public TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(options.Value.LifetimeMinutes);

    // Rol ve müşteri bilerek konmaz: her istek bunları veritabanından okur.
    public string Create(NewSession session) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = options.Value.Issuer,
        Audience = options.Value.Audience,
        Expires = session.ExpiresAt.UtcDateTime,
        Claims = new Dictionary<string, object>
        {
            [JwtRegisteredClaimNames.Sub] = session.UserId.ToString(),
            [JwtRegisteredClaimNames.Sid] = session.SessionId.ToString(),
        },
        SigningCredentials = _credentials,
    });
}
