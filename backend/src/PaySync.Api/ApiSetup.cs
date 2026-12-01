using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Infrastructure;

namespace PaySync.Api;

/// <summary>Services and pipeline of the Api. Public so that the tests can host them as they are.</summary>
public static class ApiSetup
{
    private const long MaxRequestBodyBytes = 64 * 1024;

    public static void AddApi(this WebApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        });
        // It logs the whole exception when the session check fails, and then rethrows it to
        // ApiExceptionHandler, which leaves out the message.
        builder.Logging.AddFilter("Microsoft.AspNetCore.Authentication.JwtBearer", LogLevel.None);
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
        });

        builder.Services.AddInfrastructure();
        builder.Services.AddSessionAuthentication();
        builder.Services.AddRateLimits();
        builder.Services.AddExactCors();
        builder.Services.AddApiDocs();
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        // UseExceptionHandler needs it as a fallback; ApiProblem writes the responses.
        builder.Services.AddProblemDetails();
        var enums = new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false);
        // The OpenAPI document is built with these options, the responses with those below.
        // By default numbers are also read from strings, and the document would say so.
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(enums);
            options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
        });
        builder.Services
            .AddControllers(options =>
                options.ModelMetadataDetailsProviders.Add(new SystemTextJsonValidationMetadataProvider()))
            .AddJsonOptions(options =>
            {
                options.AllowInputFormatterExceptionMessages = false;
                options.JsonSerializerOptions.Converters.Add(enums);
                options.JsonSerializerOptions.NumberHandling = JsonNumberHandling.Strict;
            })
            .ConfigureApiBehaviorOptions(options =>
            {
                options.SuppressMapClientErrors = true;
                options.InvalidModelStateResponseFactory =
                    context => ApiProblem.ValidationResult(context.HttpContext, context.ModelState);
            });
    }

    public static void UseApi(this WebApplication app)
    {
        // First, so its callback runs last and covers error responses too.
        app.Use((context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    return Task.CompletedTask;
                });
            }

            return next(context);
        });
        app.UseExceptionHandler();
        app.UseStatusCodePages(context =>
            ApiProblem.WriteAsync(context.HttpContext, context.HttpContext.Response.StatusCode));
        app.UseRouting();
        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();
        // After authorization, so the per-user limit always has a user.
        app.UseRateLimiter();

        // No registered checks run here: liveness must not touch the database.
        app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
        app.MapControllers().RequireAuthorization();
        if (app.Environment.IsDevelopment())
        {
            app.MapApiDocs();
        }
    }
}
