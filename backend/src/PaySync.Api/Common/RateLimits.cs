using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using PaySync.Api.Auth;

namespace PaySync.Api.Common;

internal sealed class RateLimitSettings
{
    [Range(1, 100_000)]
    public int PerIpPerMinute { get; set; } = 10;

    [Range(1, 100_000)]
    public int PerUserPerMinute { get; set; } = 30;
}

internal static partial class RateLimits
{
    /// <summary>For anonymous endpoints: login, registration and the email code. They share one limit.</summary>
    public const string PerIp = "per-ip";

    /// <summary>For the money and PIN endpoints. They must require authentication.</summary>
    public const string PerUser = "per-user";

    public static void AddRateLimits(this IServiceCollection services)
    {
        services.AddOptions<RateLimitSettings>().BindConfiguration("RateLimits").ValidateDataAnnotations().ValidateOnStart();
        services.AddRateLimiter(_ => { });
        services.AddOptions<RateLimiterOptions>().Configure<IOptions<RateLimitSettings>>((options, settings) =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                }

                // The status code page writes the response body.
                LogRejected(
                    context.HttpContext.RequestServices.GetRequiredService<ILogger<RateLimitSettings>>(),
                    context.HttpContext.GetEndpoint()?.DisplayName);
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(PerIp, context => Limit(GetNetwork(context), settings.Value.PerIpPerMinute));
            options.AddPolicy(PerUser, context => Limit(
                context.User.GetUserId().ToString(), settings.Value.PerUserPerMinute));
        });
    }

    private static RateLimitPartition<string> Limit(string key, int permits) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = TimeSpan.FromMinutes(1),
        });

    // One IPv6 client usually owns a whole /64, so a single address would be no limit at all.
    private static string GetNetwork(HttpContext context)
    {
        var ip = context.GetOrigin().ClientIp;
        var bytes = ip?.GetAddressBytes() ?? [];
        return Convert.ToHexString(bytes, 0, Math.Min(bytes.Length, 8));
    }

    [LoggerMessage(LogLevel.Warning, "Rate limit exceeded on {Endpoint}.")]
    private static partial void LogRejected(ILogger logger, string? endpoint);
}
