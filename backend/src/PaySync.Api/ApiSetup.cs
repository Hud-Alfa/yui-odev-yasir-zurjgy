using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Infrastructure;

namespace PaySync.Api;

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
        // Oturum kontrolü hatası ApiExceptionHandler'a yeniden fırlatılır; o mesajı yanıta koymaz.
        // JwtBearer istisnanın tamamını loglar; ApiExceptionHandler istisna mesajını loglamaz.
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
        // UseExceptionHandler yedek olarak ister; yanıtları ApiProblem yazar.
        builder.Services.AddProblemDetails();
        var enums = new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false);
        // OpenAPI belgesi bu ayarlarla, yanıtlar aşağıdakilerle üretilir.
        // Varsayılan olarak sayılar string'den de okunur ve belge bunu yansıtırdı.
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
        // En başta; geri çağrısı en son çalışır ve hata yanıtlarını da kapsar.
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
        // Yetkilendirmeden sonra; kullanıcı başına limit hep bir kullanıcı bulur.
        app.UseRateLimiter();

        // Kayıtlı kontrol çalışmaz: liveness veritabanına dokunmamalı.
        app.MapHealthChecks("/health/live", new() { Predicate = _ => false });
        app.MapHealthChecks("/health/ready");
        app.MapControllers().RequireAuthorization();
        if (app.Environment.IsDevelopment())
        {
            app.MapApiDocs();
        }
    }
}
