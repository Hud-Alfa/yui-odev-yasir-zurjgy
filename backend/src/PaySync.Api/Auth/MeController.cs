using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mime;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PaySync.Api.Common;
using PaySync.Application.Auth;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;

namespace PaySync.Api.Auth;

[ApiController]
[Route("api/v1/me")]
[Tags("Me")]
[ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated,
    "the token or its session is missing or not valid.")]
[ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
public sealed class MeController(IAuthService auth, IPinService pins) : ControllerBase
{
    private const string PasswordErrors = ErrorCodes.PasswordIncorrect + ", " + ErrorCodes.PasswordLocked;

    [HttpGet]
    [EndpointSummary("Get the signed-in user")]
    [ProducesResponseType<MeResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem.")]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var profile = await auth.GetProfileAsync(User.GetUserId(), ct);
        return Ok(new MeResponse(
            profile.UserId, profile.Email, profile.Role, profile.CustomerId, profile.CustomerStatus, profile.PinStatus));
    }

    [HttpPost("pin/codes")]
    [EndpointSummary("Ask for the emailed code that is needed to set the PIN")]
    [Authorize(Roles = nameof(UserRole.Customer))]
    [EnableRateLimiting(RateLimits.PerUser)]
    [ProducesResponseType(StatusCodes.Status202Accepted, Description = "The code was queued for sending.")]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only customers have a PIN.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity, PasswordErrors + ", " + ErrorCodes.CustomerNotActive,
        "no code was issued.")]
    [ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
        "too many requests or codes. Retry after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem.")]
    public async Task<IActionResult> RequestPinCode(PinCodeRequest request)
    {
        var result = await pins.RequestCodeAsync(User.GetUserId(), request.Password, HttpContext.GetOrigin());
        if (result.RetryAfter is { } retryAfter)
        {
            Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return ApiProblem.Result(HttpContext, StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited);
        }

        return result.Error is null
            ? Accepted()
            : ApiProblem.Result(HttpContext, StatusCodes.Status422UnprocessableEntity, result.Error);
    }

    [HttpPost("pin")]
    [EndpointSummary("Set the PIN, also when it was forgotten or locked")]
    [Authorize(Roles = nameof(UserRole.Customer))]
    [EnableRateLimiting(RateLimits.PerUser)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed,
        "the request is not valid, or the PIN is too easy to guess.")]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only customers have a PIN.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity,
        PasswordErrors + ", " + ErrorCodes.VerificationCodeInvalid + ", " + ErrorCodes.CustomerNotActive,
        "the PIN was not changed.")]
    [ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
        "retry after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "the key of the code is not configured, and the code was not used or counted. Or a temporary "
        + "database problem, and the outcome may be unknown.")]
    public async Task<IActionResult> SetPin(SetPinRequest request)
    {
        var error = await pins.SetPinAsync(
            User.GetUserId(), request.Password, request.Code, request.Pin, HttpContext.GetOrigin());
        return error switch
        {
            null => NoContent(),
            ErrorCodes.TemporarilyUnavailable =>
                ApiProblem.Result(HttpContext, StatusCodes.Status503ServiceUnavailable, error),
            _ => ApiProblem.Result(HttpContext, StatusCodes.Status422UnprocessableEntity, error),
        };
    }
}

/// <summary>Admins have only the first three fields.</summary>
public sealed record MeResponse(
    Guid UserId,
    string Email,
    UserRole Role,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? CustomerId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CustomerStatus? CustomerStatus = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PinStatus? PinStatus = null);

public sealed class PinCodeRequest
{
    [Required]
    [StringLength(LoginRequest.MaxPasswordLength)]
    public string Password { get; init; } = "";
}

public sealed class SetPinRequest : IValidatableObject
{
    [Required]
    [StringLength(LoginRequest.MaxPasswordLength)]
    public string Password { get; init; } = "";

    [Required]
    [RegularExpression(VerifyEmailRequest.CodePattern)]
    public string Code { get; init; } = "";

    [Required]
    [RegularExpression("[0-9]{6}")]
    public string Pin { get; init; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!PinRules.IsAllowed(Pin))
        {
            // Used as it is, unlike the names that come from attributes.
            yield return new ValidationResult(
                "The PIN must not be one repeated digit or a sequence.", [JsonNamingPolicy.CamelCase.ConvertName(nameof(Pin))]);
        }
    }
}
