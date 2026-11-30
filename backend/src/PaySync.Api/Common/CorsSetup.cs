using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;

namespace PaySync.Api.Common;

internal sealed class CorsSettings : IValidatableObject
{
    public string[] AllowedOrigins { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        // Anything else either never matches a browser's Origin header or, like "*", matches all of them.
        if (!AllowedOrigins.All(IsExactOrigin))
        {
            yield return new ValidationResult(
                "Cors:AllowedOrigins entries must be exact origins such as https://app.example.com.",
                [nameof(AllowedOrigins)]);
        }
    }

    private static bool IsExactOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.GetLeftPart(UriPartial.Authority) == origin
        && !origin.Contains('*')
        && !origin.Contains('@');
}

internal static class CorsSetup
{
    public static void AddExactCors(this IServiceCollection services)
    {
        services.AddOptions<CorsSettings>().BindConfiguration("Cors").ValidateDataAnnotations().ValidateOnStart();
        services.AddCors();
        services.AddOptions<CorsOptions>().Configure<IOptions<CorsSettings>>((options, settings) =>
            options.AddDefaultPolicy(policy => policy
                .WithOrigins(settings.Value.AllowedOrigins)
                .WithMethods("GET", "POST", "PUT", "PATCH")
                .WithHeaders("Authorization", "Content-Type", "Idempotency-Key")
                .WithExposedHeaders("Location", "Retry-After", "Content-Disposition")));
    }
}
