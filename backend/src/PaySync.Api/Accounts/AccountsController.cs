using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Application.Accounts;
using PaySync.Domain.Accounts;
using PaySync.Domain.Common;
using PaySync.Domain.Users;

namespace PaySync.Api.Accounts;

[ApiController]
[Route("api/v1")]
[Tags("Accounts")]
[ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
[ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated,
    "the token or its session is missing or not valid.")]
[ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
[ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
    "temporary database problem.")]
public sealed class AccountsController(IAccountService accounts) : ControllerBase
{
    [HttpPost("customers/{id}/accounts")]
    [EndpointSummary("Open an account for an active customer")]
    [ProducesResponseType<AccountResponse>(StatusCodes.Status201Created, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound,
        "there is no such customer, or you are another one.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity,
        ErrorCodes.CustomerNotActive + ", " + ErrorCodes.AccountLimitReached,
        "no account was opened. Closed accounts do not count towards the limit.")]
    public async Task<IActionResult> Open(Guid id, OpenAccountRequest request, CancellationToken ct)
    {
        var result = await accounts.OpenAsync(
            id, User.GetCustomerScope(), request.Currency, User.GetUserId(), HttpContext.GetOrigin(), ct);
        return result.Account is { } account
            ? StatusCode(StatusCodes.Status201Created, AccountResponse.From(account))
            : ApiProblem.Result(HttpContext, result.Error!);
    }

    [HttpGet("customers/{id}/accounts")]
    [EndpointSummary("List the accounts of a customer, also the closed ones, oldest first")]
    [ProducesResponseType<IEnumerable<AccountResponse>>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound,
        "there is no such customer, or you are another one.")]
    public async Task<IActionResult> List(Guid id, [FromQuery, EnumName] AccountStatus? status, CancellationToken ct) =>
        await accounts.ListAsync(id, User.GetCustomerScope(), status, ct) is { } found
            ? Ok(found.Select(AccountResponse.From))
            : ApiProblem.Result(HttpContext, ErrorCodes.NotFound);

    [HttpGet("accounts/{id}")]
    [EndpointSummary("Get an account with its balance")]
    [ProducesResponseType<AccountResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "not found, or not your own account.")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await accounts.FindAsync(id, User.GetCustomerScope(), ct) is { } account
            ? Ok(AccountResponse.From(account))
            : ApiProblem.Result(HttpContext, ErrorCodes.NotFound);

    [HttpPatch("accounts/{id}/status")]
    [EndpointSummary("Make an account active or passive")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [ProducesResponseType<AccountResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only admins can change the status.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "there is no such account.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.InvalidStateTransition,
        "the account is closed or already has this status.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    public async Task<IActionResult> ChangeStatus(Guid id, AccountStatusRequest request, CancellationToken ct)
    {
        var result = await accounts.ChangeStatusAsync(
            id, request.Status!.Value, request.Reason, User.GetUserId(), HttpContext.GetOrigin(), ct);
        return result.Account is { } account
            ? Ok(AccountResponse.From(account))
            : ApiProblem.Result(HttpContext, result.Error!);
    }
}

public sealed class OpenAccountRequest
{
    [Required]
    [AllowedValues("TRY")]
    public string Currency { get; init; } = "";
}

public sealed class AccountStatusRequest : ReasonRequest
{
    /// <summary>Active or Passive. Only a closure request can close an account.</summary>
    [Required]
    [DeniedValues(AccountStatus.Closed)]
    public AccountStatus? Status { get; init; }
}

public sealed record AccountResponse(
    Guid Id,
    string AccountNumber,
    string Currency,
    string Balance,
    AccountStatus Status,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ClosedAt = null)
{
    // Only system accounts have no balance, and none of them gets here.
    internal static AccountResponse From(Account account) => new(
        account.Id,
        account.AccountNumber,
        account.Currency,
        AmountText.Format(account.Balance!.Value),
        account.Status,
        account.CreatedAt,
        account.ClosedAt);
}
