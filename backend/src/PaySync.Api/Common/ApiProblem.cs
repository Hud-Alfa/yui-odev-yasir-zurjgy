using System.Data.Common;
using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.WebUtilities;
using PaySync.Application.Auditing;
using PaySync.Domain.Common;

namespace PaySync.Api.Common;

internal static class ApiProblem
{
    public const string ContentType = "application/problem+json";
    public const string RemainingAttempts = "remainingAttempts";
    public const string TransactionReference = "transactionReference";

    public static string GetTraceId(this HttpContext context) =>
        Activity.Current?.TraceId.ToHexString() ?? context.TraceIdentifier;

    // Forwarded başlıkları okunmaz: güvenilir proxy olmadan herkes ayarlayabilir.
    public static RequestOrigin GetOrigin(this HttpContext context)
    {
        var ip = context.Connection.RemoteIpAddress;
        return new RequestOrigin(context.GetTraceId(), ip?.IsIPv4MappedToIPv6 == true ? ip.MapToIPv4() : ip);
    }

    public static Task WriteAsync(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(
            Fill(new ProblemDetails(), context, status, code: null), options: null, ContentType, context.RequestAborted);
    }

    public static ObjectResult Result(
        HttpContext context, int status, string code, string? transactionReference = null)
    {
        var problem = Fill(new ProblemDetails(), context, status, code);
        if (transactionReference is not null)
        {
            problem.Extensions[TransactionReference] = transactionReference;
        }

        return ToResult(problem);
    }

    public static ObjectResult Result(HttpContext context, string code, string? transactionReference = null) => Result(
        context,
        code switch
        {
            ErrorCodes.InvalidCursor => StatusCodes.Status400BadRequest,
            ErrorCodes.NotFound => StatusCodes.Status404NotFound,
            ErrorCodes.ConcurrencyConflict or ErrorCodes.InvalidStateTransition or ErrorCodes.TransactionInProgress =>
                StatusCodes.Status409Conflict,
            ErrorCodes.InternalError or ErrorCodes.IntegrityCheckFailed => StatusCodes.Status500InternalServerError,
            ErrorCodes.TemporarilyUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status422UnprocessableEntity,
        },
        code,
        transactionReference);

    public static ObjectResult PinIncorrectResult(HttpContext context, int remainingAttempts)
    {
        var problem = Fill(
            new ProblemDetails(), context, StatusCodes.Status422UnprocessableEntity, ErrorCodes.PinIncorrect);
        problem.Extensions[RemainingAttempts] = remainingAttempts;
        return ToResult(problem);
    }

    public static ObjectResult ValidationResult(HttpContext context, ModelStateDictionary modelState) =>
        ToResult(Fill(new ValidationProblemDetails(modelState), context, StatusCodes.Status400BadRequest, code: null));

    private static ObjectResult ToResult(ProblemDetails problem) =>
        new(problem) { StatusCode = problem.Status, ContentTypes = { ContentType } };

    private static ProblemDetails Fill(ProblemDetails problem, HttpContext context, int status, string? code)
    {
        // Kod sorunu tanımlar; "about:blank" başlığı HTTP reason phrase yapar.
        problem.Type = "about:blank";
        problem.Title = ReasonPhrases.GetReasonPhrase(status);
        problem.Status = status;
        problem.Extensions["code"] = code ?? DefaultCode(status);
        problem.Extensions["traceId"] = context.GetTraceId();
        return problem;
    }

    private static string DefaultCode(int status) => status switch
    {
        StatusCodes.Status401Unauthorized => ErrorCodes.Unauthenticated,
        StatusCodes.Status403Forbidden => ErrorCodes.Forbidden,
        StatusCodes.Status404NotFound => ErrorCodes.NotFound,
        StatusCodes.Status429TooManyRequests => ErrorCodes.RateLimited,
        StatusCodes.Status503ServiceUnavailable => ErrorCodes.TemporarilyUnavailable,
        // Yanlış metot, media type, boyut vb.
        < 500 => ErrorCodes.ValidationFailed,
        _ => ErrorCodes.InternalError,
    };
}

internal sealed partial class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        // Sunucu kötü istek için üretir, örneğin çok büyük gövde.
        if (exception is BadHttpRequestException badRequest)
        {
            await ApiProblem.WriteAsync(context, badRequest.StatusCode);
            return true;
        }

        // EF veritabanı hatalarını sarmalar.
        var database = Causes(exception).OfType<DbException>().FirstOrDefault();
        // Mesajlar bağlantı dizesini veya kullanıcı girdisini alıntılayabilir; loglanmaz.
        LogFailure(logger, string.Join(" > ", Causes(exception).Select(e => e.GetType().Name)), database?.SqlState, exception.StackTrace);
        await ApiProblem.WriteAsync(
            context,
            database?.IsTransient == true ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status500InternalServerError);
        return true;
    }

    private static IEnumerable<Exception> Causes(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }

    [LoggerMessage(LogLevel.Error, "Request failed ({ExceptionTypes}, SQLSTATE {SqlState}) at {StackTrace}")]
    private static partial void LogFailure(ILogger logger, string exceptionTypes, string? sqlState, string? stackTrace);
}
