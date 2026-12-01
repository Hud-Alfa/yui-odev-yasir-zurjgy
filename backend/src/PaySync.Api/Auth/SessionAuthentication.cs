using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using PaySync.Application.Auth;
using PaySync.Domain.Users;

namespace PaySync.Api.Auth;

internal static class SessionAuthentication
{
    private const string RoleClaim = "role";
    private const string CustomerClaim = "customer_id";

    public static void AddSessionAuthentication(this IServiceCollection services)
    {
        services.AddOptions<JwtOptions>().BindConfiguration("Jwt").ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<TokenIssuer>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                bearer.MapInboundClaims = false;
                bearer.SaveToken = false;
                bearer.IncludeErrorDetails = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Value.Issuer,
                    ValidAudience = jwt.Value.Audience,
                    IssuerSigningKey = jwt.Value.CreateKey(),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ClockSkew = TimeSpan.Zero,
                };
                bearer.Events = new JwtBearerEvents { OnTokenValidated = LoadCurrentUserAsync };
            });
        services.AddAuthorization();
    }

    public static Guid GetUserId(this ClaimsPrincipal user) => GetId(user, JwtRegisteredClaimNames.Sub);

    public static Guid GetSessionId(this ClaimsPrincipal user) => GetId(user, JwtRegisteredClaimNames.Sid);

    /// <summary>For customers only; admins have none.</summary>
    public static Guid GetCustomerId(this ClaimsPrincipal user) => GetId(user, CustomerClaim);

    /// <summary>
    /// The only customer whose records the caller may use. Null for an admin, who may use all of them.
    /// </summary>
    public static Guid? GetCustomerScope(this ClaimsPrincipal user) =>
        user.IsInRole(nameof(UserRole.Admin)) ? null : user.GetCustomerId();

    private static Guid GetId(ClaimsPrincipal user, string claim) =>
        Guid.Parse(user.FindFirstValue(claim) ?? throw new InvalidOperationException($"No {claim} claim."));

    private static async Task LoadCurrentUserAsync(TokenValidatedContext context)
    {
        var token = context.Principal!;
        if (!Guid.TryParse(token.FindFirstValue(JwtRegisteredClaimNames.Sid), out var sessionId)
            || !Guid.TryParse(token.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId))
        {
            context.Fail("The token does not identify a session.");
            return;
        }

        var auth = context.HttpContext.RequestServices.GetRequiredService<IAuthService>();
        var user = await auth.FindCurrentUserAsync(sessionId, userId, context.HttpContext.RequestAborted);
        if (user is null)
        {
            context.Fail("The session is not valid.");
            return;
        }

        // Replaces every claim of the token, so a role inside a token never counts.
        List<Claim> claims =
        [
            new(JwtRegisteredClaimNames.Sub, user.UserId.ToString()),
            new(JwtRegisteredClaimNames.Sid, user.SessionId.ToString()),
            new(RoleClaim, user.Role.ToString()),
        ];
        if (user.CustomerId is { } customerId)
        {
            claims.Add(new Claim(CustomerClaim, customerId.ToString()));
        }

        context.Principal = new ClaimsPrincipal(
            new ClaimsIdentity(claims, context.Scheme.Name, JwtRegisteredClaimNames.Sub, RoleClaim));
    }
}
