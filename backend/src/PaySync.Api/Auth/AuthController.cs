using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PaySync.Api.Common;
using PaySync.Application.Auth;
using PaySync.Domain.Common;

namespace PaySync.Api.Auth;

[ApiController]
[Route("api/v1/auth")]
[Tags("Auth")]
[ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
public sealed class AuthController(IAuthService auth, IRegistrationService registrations) : ControllerBase
{
    // Looking up an unknown email is faster than the rest, so both code endpoints take at
    // least this long. It hides the difference unless the database is slower than that.
    private static readonly TimeSpan MinCodeResponseTime = TimeSpan.FromMilliseconds(300);

    [HttpPost("login")]
    [EndpointSummary("Sign in with an email and password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.PerIp)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
    [ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.InvalidCredentials,
        "sign-in was refused, for a reason that is not given.")]
    [ProblemResponse(StatusCodes.Status403Forbidden,
        ErrorCodes.EmailNotVerified + ", " + ErrorCodes.CustomerPendingApproval + ", " + ErrorCodes.CustomerRejected,
        "the password is right, but the customer cannot sign in.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
        "retry after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem.")]
    public async Task<IActionResult> Login(LoginRequest request, [FromServices] TokenIssuer tokens)
    {
        var result = await auth.LoginAsync(request.Email, request.Password, tokens.Lifetime, HttpContext.GetOrigin());
        return result.Session is { } session
            ? Ok(new LoginResponse(tokens.Create(session), session.ExpiresAt))
            : ApiProblem.Result(
                HttpContext,
                result.Error == ErrorCodes.InvalidCredentials
                    ? StatusCodes.Status401Unauthorized
                    : StatusCodes.Status403Forbidden,
                result.Error!);
    }

    // MVC reads a form body even though logout does not use one, hence the 400.
    [HttpPost("logout")]
    [EndpointSummary("End the current session")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed,
        "the request has a form body that cannot be read.")]
    [ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated,
        "the token or its session is missing or not valid.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem.")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(User.GetSessionId(), User.GetUserId(), HttpContext.GetOrigin(), ct);
        return NoContent();
    }

    [HttpPost("email-verification")]
    [EndpointSummary("Verify an email address with the code that was sent to it")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.PerIp)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity, ErrorCodes.VerificationCodeInvalid,
        "the same answer for an unknown email and for a wrong, expired, used or replaced code.")]
    [ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
        "retry after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "the key of the code is not configured, and the attempt was not counted. Or a temporary "
        + "database problem, and the outcome may be unknown.")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request)
    {
        var minimum = Task.Delay(MinCodeResponseTime);
        var error = await registrations.VerifyEmailAsync(request.Email, request.Code, HttpContext.GetOrigin());
        await minimum;
        return error switch
        {
            null => NoContent(),
            ErrorCodes.TemporarilyUnavailable =>
                ApiProblem.Result(HttpContext, StatusCodes.Status503ServiceUnavailable, error),
            _ => ApiProblem.Result(HttpContext, StatusCodes.Status422UnprocessableEntity, error),
        };
    }

    [HttpPost("email-verification/resend")]
    [EndpointSummary("Ask for a new email verification code")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.PerIp)]
    [ProducesResponseType(StatusCodes.Status202Accepted,
        Description = "Always the same answer, whether or not a code is sent.")]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
        "retry after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem.")]
    public async Task<IActionResult> ResendEmailCode(ResendEmailCodeRequest request, CancellationToken ct)
    {
        var minimum = Task.Delay(MinCodeResponseTime, CancellationToken.None);
        await registrations.ResendEmailCodeAsync(request.Email, HttpContext.GetOrigin(), ct);
        await minimum;
        return Accepted();
    }
}

public sealed class LoginRequest
{
    /// <summary>Limits the work an unauthenticated caller can ask for.</summary>
    public const int MaxPasswordLength = 128;

    [Required]
    [StringLength(256)]
    [EmailInput]
    public string Email { get; init; } = "";

    [Required]
    [StringLength(MaxPasswordLength)]
    public string Password { get; init; } = "";
}

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt);

public sealed class VerifyEmailRequest
{
    public const string CodePattern = "[0-9]{6}";

    [Required]
    [StringLength(256)]
    [EmailInput]
    public string Email { get; init; } = "";

    [Required]
    [RegularExpression(CodePattern)]
    public string Code { get; init; } = "";
}

public sealed class ResendEmailCodeRequest
{
    [Required]
    [StringLength(256)]
    [EmailInput]
    public string Email { get; init; } = "";
}
