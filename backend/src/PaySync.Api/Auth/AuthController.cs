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
[ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError, ApiProblem.ContentType,
    Description = ErrorCodes.InternalError + ": unexpected error.")]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, ApiProblem.ContentType,
    Description = ErrorCodes.TemporarilyUnavailable + ": temporary database problem.")]
public sealed class AuthController(IAuthService auth) : ControllerBase
{
    [HttpPost("login")]
    [EndpointSummary("Sign in with an email and password")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.PerIp)]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType,
        Description = ErrorCodes.ValidationFailed + ": the request is not valid.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, ApiProblem.ContentType,
        Description = ErrorCodes.InvalidCredentials + ": sign-in was refused, for a reason that is not given.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status408RequestTimeout, ApiProblem.ContentType,
        Description = ErrorCodes.ValidationFailed + ": the body was sent too slowly.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status413PayloadTooLarge, ApiProblem.ContentType,
        Description = ErrorCodes.ValidationFailed + ": the body is too large.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status415UnsupportedMediaType, ApiProblem.ContentType,
        Description = ErrorCodes.ValidationFailed + ": the body is not JSON.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests, ApiProblem.ContentType,
        Description = ErrorCodes.RateLimited + ": retry after the seconds in Retry-After.")]
    public async Task<IActionResult> Login(
        LoginRequest request, [FromServices] TokenIssuer tokens, CancellationToken ct)
    {
        var session = await auth.LoginAsync(
            request.Email, request.Password, tokens.Lifetime, HttpContext.GetOrigin(), ct);
        return session is null
            ? ApiProblem.Result(HttpContext, StatusCodes.Status401Unauthorized, ErrorCodes.InvalidCredentials)
            : Ok(new LoginResponse(tokens.Create(session), session.ExpiresAt));
    }

    // MVC reads a form body even though logout does not use one, hence the 400.
    [HttpPost("logout")]
    [EndpointSummary("End the current session")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType,
        Description = ErrorCodes.ValidationFailed + ": the request has a form body that cannot be read.")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, ApiProblem.ContentType,
        Description = ErrorCodes.Unauthenticated + ": the token or its session is missing or not valid.")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(User.GetSessionId(), User.GetUserId(), HttpContext.GetOrigin(), ct);
        return NoContent();
    }
}

public sealed class LoginRequest
{
    /// <summary>Limits the work an unauthenticated caller can ask for.</summary>
    public const int MaxPasswordLength = 128;

    // PostgreSQL text cannot hold a NUL character.
    [Required]
    [StringLength(256)]
    [RegularExpression(@"\P{Cc}+", ErrorMessage = "The email contains a control character.")]
    public string Email { get; init; } = "";

    [Required]
    [StringLength(MaxPasswordLength)]
    public string Password { get; init; } = "";
}

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt);
