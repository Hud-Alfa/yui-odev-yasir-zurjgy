using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Application.Auth;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;

namespace PaySync.Api.Customers;

[ApiController]
[Route("api/v1/customers")]
[Tags("Customers")]
[ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
[ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
    "temporary database problem.")]
public sealed class CustomersController(IRegistrationService registrations) : ControllerBase
{
    [HttpPost]
    [EndpointSummary("Register a customer, who then verifies the email and waits for approval")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimits.PerIp)]
    [ProducesResponseType<RegisterResponse>(StatusCodes.Status201Created, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.EmailAlreadyRegistered, "the email is already registered.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
        "retry after the seconds in Retry-After.")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
    {
        var result = await registrations.RegisterAsync(
            new Registration(request.Email, request.Password, request.FirstName, request.LastName, request.Phone),
            HttpContext.GetOrigin(),
            ct);
        if (result.Customer is { } customer)
        {
            return StatusCode(
                StatusCodes.Status201Created,
                new RegisterResponse(customer.Id, customer.CustomerNumber, customer.Status));
        }

        if (result.PasswordErrors.Count == 0)
        {
            return ApiProblem.Result(HttpContext, StatusCodes.Status409Conflict, ErrorCodes.EmailAlreadyRegistered);
        }

        foreach (var error in result.PasswordErrors)
        {
            ModelState.AddModelError("password", error);
        }

        return ApiProblem.ValidationResult(HttpContext, ModelState);
    }
}

public abstract class CustomerProfileInput
{
    [Required]
    [StringLength(100)]
    [RegularExpression(TextInput.NoControlCharacters)]
    public string FirstName { get; init; } = "";

    [Required]
    [StringLength(100)]
    [RegularExpression(TextInput.NoControlCharacters)]
    public string LastName { get; init; } = "";

    // The minimum rejects an empty string, which the pattern alone would accept.
    [StringLength(16, MinimumLength = 9)]
    [RegularExpression("[+][1-9][0-9]{7,14}")]
    public string? Phone { get; init; }
}

public sealed class RegisterRequest : CustomerProfileInput
{
    // Plain ASCII addresses only. Emails are sent here, so nothing that could end or extend a
    // header gets through. 254 is the longest address SMTP allows.
    [Required]
    [StringLength(254)]
    [RegularExpression(@"[A-Za-z0-9_%+'-]+(\.[A-Za-z0-9_%+'-]+)*@[A-Za-z0-9-]+(\.[A-Za-z0-9-]+)+")]
    public string Email { get; init; } = "";

    [Required]
    [StringLength(LoginRequest.MaxPasswordLength)]
    public string Password { get; init; } = "";
}

public sealed record RegisterResponse(Guid CustomerId, string CustomerNumber, CustomerStatus Status);
