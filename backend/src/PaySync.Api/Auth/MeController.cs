using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mime;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PaySync.Api.Common;
using PaySync.Application.Auth;
using PaySync.Application.Customers;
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
public sealed class MeController(IAuthService auth, IPinService pins, ICustomerService customers) : ControllerBase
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
        // Customers always get a transactionLimit, even when it is null, and admins never do.
        return profile.Limits is { } limits
            ? Ok(new MeResponse(
                profile.UserId,
                profile.Email,
                profile.Role,
                profile.CustomerId,
                profile.CustomerStatus,
                profile.PinStatus,
                AmountText.Format(limits.Personal),
                AmountText.Format(limits.SystemMax),
                AmountText.Format(limits.Effective)))
            : Ok(new { profile.UserId, profile.Email, profile.Role });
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

    [HttpPut("transaction-limit")]
    [EndpointSummary("Set the personal limit for one transfer or withdrawal")]
    [Authorize(Roles = nameof(UserRole.Customer))]
    [EnableRateLimiting(RateLimits.PerUser)]
    [ProducesResponseType<TransactionLimitResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed,
        "the request is not valid, or the amount is above the system limit. The PIN was not checked.")]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only customers have a limit.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity,
        ErrorCodes.PinNotSet + ", " + ErrorCodes.PinLocked + ", " + ErrorCodes.PinIncorrect + ", "
        + ErrorCodes.CustomerNotActive,
        "the limit was not changed. The wrong PIN that locks it is answered with PIN_LOCKED.")]
    [ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
        "retry after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "the key of the PIN is not configured, and the attempt was not counted. Or a temporary "
        + "database problem, and the outcome may be unknown. Do not retry automatically.")]
    public async Task<IActionResult> SetTransactionLimit(TransactionLimitRequest request)
    {
        var result = await customers.SetTransactionLimitAsync(
            User.GetCustomerId(),
            User.GetUserId(),
            AmountText.Parse(request.Amount),
            request.Pin,
            HttpContext.GetOrigin());
        if (result.Limits is { } limits)
        {
            return Ok(new TransactionLimitResponse(
                AmountText.Format(limits.Personal)!,
                AmountText.Format(limits.SystemMax),
                AmountText.Format(limits.Effective)));
        }

        if (result.Error == ErrorCodes.ValidationFailed)
        {
            ModelState.AddModelError("amount", "The amount must be above 0 and not above the system limit.");
            return ApiProblem.ValidationResult(HttpContext, ModelState);
        }

        return result.RemainingAttempts is { } remainingAttempts
            ? ApiProblem.PinIncorrectResult(HttpContext, remainingAttempts)
            : ApiProblem.Result(HttpContext, result.Error!);
    }
}

/// <summary>Admins have only the first three fields.</summary>
public sealed record MeResponse(
    Guid UserId,
    string Email,
    UserRole Role,
    Guid? CustomerId = null,
    CustomerStatus? CustomerStatus = null,
    PinStatus? PinStatus = null,
    string? TransactionLimit = null,
    string? SystemMaxTransactionLimit = null,
    string? EffectiveTransactionLimit = null);

public sealed class TransactionLimitRequest
{
    [Required]
    [RegularExpression(AmountText.Pattern)]
    public string Amount { get; init; } = "";

    [Required]
    [RegularExpression("[0-9]{6}")]
    public string Pin { get; init; } = "";
}

/// <param name="TransactionLimit">The personal limit.</param>
/// <param name="EffectiveTransactionLimit">The lower of the two limits.</param>
public sealed record TransactionLimitResponse(
    string TransactionLimit, string SystemMaxTransactionLimit, string EffectiveTransactionLimit);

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
