using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using PaySync.Api.Payments;
using Scalar.AspNetCore;

namespace PaySync.Api.Common;

internal static class ApiDocs
{
    private const string Scheme = "Bearer";

    public static void AddApiDocs(this IServiceCollection services) => services.AddOpenApi(options =>
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info = new OpenApiInfo { Title = "PaySync API", Version = "v1" };
            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
            {
                [Scheme] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                },
            };
            return Task.CompletedTask;
        });
        options.AddOperationTransformer((operation, context, _) =>
        {
            // UseApi her controller'ı korur; yalnızca [AllowAnonymous] bir işlemi herkese açık yapar.
            if (!context.Description.ActionDescriptor.EndpointMetadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(Scheme, context.Document)] = [],
                    },
                ];
            }

            // [Required] kullanılamaz: eksik anahtarın kendi hata kodu var.
            foreach (var parameter in operation.Parameters?.OfType<OpenApiParameter>() ?? [])
            {
                parameter.Required |= parameter.Name == PaymentsController.IdempotencyKeyHeader;
            }

            return Task.CompletedTask;
        });
        options.AddSchemaTransformer((schema, context, _) =>
        {
            if (context.JsonTypeInfo.Type.IsAssignableTo(typeof(ProblemDetails)))
            {
                // ApiProblem bu alanları hep gönderir, detail ve instance'ı hiç.
                var properties = schema.Properties!;
                properties.Remove("detail");
                properties.Remove("instance");
                string[] texts = ["type", "title", "code", "traceId"];
                foreach (var name in texts)
                {
                    properties[name] = new OpenApiSchema { Type = JsonSchemaType.String };
                }

                properties["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" };
                schema.Required = new HashSet<string>([.. texts, "status"]);
                if (context.JsonTypeInfo.Type == typeof(ProblemDetails))
                {
                    properties[ApiProblem.RemainingAttempts] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Integer,
                        Format = "int32",
                        Description = "Only with PIN_INCORRECT: how many attempts are left.",
                    };
                    properties[ApiProblem.TransactionReference] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Description = "Only for a recorded payment: its transaction number.",
                    };
                }
            }

            return Task.CompletedTask;
        });
    });

    public static void MapApiDocs(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapOpenApi();
        // Scalar varsayılan olarak ya da tıklamayla kendi servislerine bağlanır. Hepsi kapalı;
        // script CDN yerine paketten gelir.
        endpoints.MapScalarApiReference(options =>
        {
            options.PersistentAuthentication = false;
            options.PersistSelectedClient = false;
            options.Telemetry = false;
            options.DefaultFonts = false;
            options.ShowDeveloperTools = DeveloperToolsVisibility.Never;
            options.HideClientButton = true;
            options.Agent = new ScalarAgentOptions { Disabled = true };
            options.Mcp = new ScalarMcpOptions { Disabled = true };
        });
    }
}
