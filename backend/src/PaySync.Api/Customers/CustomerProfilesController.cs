using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Application.Common;
using PaySync.Application.Customers;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;

namespace PaySync.Api.Customers;

// Registration is in its own controller because it is public.
[ApiController]
[Route("api/v1/customers")]
[Tags("Customers")]
[ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
[ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated,
    "the token or its session is missing or not valid.")]
[ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
[ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
    "temporary database problem.")]
public sealed class CustomerProfilesController(ICustomerService customers, IOptions<LimitOptions> limits)
    : ControllerBase
{
    private const string NewestFirst = "-createdAt";
    private const string OldestFirst = "createdAt";

    [HttpGet]
    [EndpointSummary("List the customers")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [ProducesResponseType<CustomerPage>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only admins can list customers.")]
    public async Task<IActionResult> List(
        [FromQuery, RegularExpression("[0-9]{10}")] string? customerNumber,
        [FromQuery, StringLength(256), EmailInput] string? email,
        [FromQuery, StringLength(201), RegularExpression(TextInput.NoControlCharacters)] string? name,
        [FromQuery, EnumName] CustomerStatus? status,
        CancellationToken ct,
        [FromQuery, Range(1, int.MaxValue)] int page = 1,
        [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery, AllowedValues(NewestFirst, OldestFirst)] string sort = NewestFirst)
    {
        if (page > limits.Value.MaxPage)
        {
            ModelState.AddModelError(nameof(page), $"The last page is {limits.Value.MaxPage}. Use a filter instead.");
            return ApiProblem.ValidationResult(HttpContext, ModelState);
        }

        var filter = new CustomerFilter(customerNumber, email, name, status, sort == OldestFirst);
        return Ok(await customers.ListAsync(filter, page, pageSize, ct));
    }

    [HttpGet("{id}")]
    [EndpointSummary("Get a customer")]
    [ProducesResponseType<CustomerProfile>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "not found, or not your own profile.")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) =>
        await customers.FindAsync(id, User.GetCustomerScope(), ct) is { } customer
            ? Ok(customer)
            : ApiProblem.Result(HttpContext, ErrorCodes.NotFound);

    [HttpPut("{id}")]
    [EndpointSummary("Update the name and phone of a customer")]
    [ProducesResponseType<CustomerProfile>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "not found, or not your own profile.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.ConcurrencyConflict,
        "the customer has changed since this version. Read it again.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    public async Task<IActionResult> Update(Guid id, UpdateCustomerRequest request, CancellationToken ct) =>
        ToResponse(await customers.UpdateAsync(
            id,
            User.GetCustomerScope(),
            new CustomerUpdate(request.FirstName, request.LastName, request.Phone, request.Version!.Value),
            User.GetUserId(),
            HttpContext.GetOrigin(),
            ct));

    [HttpPost("{id}/approve")]
    [EndpointSummary("Approve a customer who waits for approval")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [ProducesResponseType<CustomerProfile>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only admins can change the status.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "there is no such customer.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.InvalidStateTransition,
        "the customer does not wait for approval.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity, ErrorCodes.EmailNotVerified,
        "the customer has not verified the email yet.")]
    public Task<IActionResult> Approve(Guid id, CancellationToken ct) =>
        ChangeStatusAsync(id, CustomerStatus.PendingApproval, CustomerStatus.Active, reason: null, ct);

    [HttpPost("{id}/reject")]
    [EndpointSummary("Reject a customer who waits for approval, which is final")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [ProducesResponseType<CustomerProfile>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only admins can change the status.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "there is no such customer.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.InvalidStateTransition,
        "the customer does not wait for approval.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    public Task<IActionResult> Reject(Guid id, ReasonRequest request, CancellationToken ct) =>
        ChangeStatusAsync(id, CustomerStatus.PendingApproval, CustomerStatus.Rejected, request.Reason, ct);

    [HttpPost("{id}/suspend")]
    [EndpointSummary("Suspend an active customer, who can still sign in, read and update the profile")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [ProducesResponseType<CustomerProfile>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only admins can change the status.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "there is no such customer.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.InvalidStateTransition, "the customer is not active.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    public Task<IActionResult> Suspend(Guid id, ReasonRequest request, CancellationToken ct) =>
        ChangeStatusAsync(id, CustomerStatus.Active, CustomerStatus.Suspended, request.Reason, ct);

    [HttpPost("{id}/reactivate")]
    [EndpointSummary("Reactivate a suspended customer")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [ProducesResponseType<CustomerProfile>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only admins can change the status.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "there is no such customer.")]
    [ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.InvalidStateTransition, "the customer is not suspended.")]
    [ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
    [ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
    public Task<IActionResult> Reactivate(Guid id, ReasonRequest request, CancellationToken ct) =>
        ChangeStatusAsync(id, CustomerStatus.Suspended, CustomerStatus.Active, request.Reason, ct);

    private async Task<IActionResult> ChangeStatusAsync(
        Guid id, CustomerStatus from, CustomerStatus to, string? reason, CancellationToken ct) =>
        ToResponse(await customers.ChangeStatusAsync(
            id, from, to, reason, User.GetUserId(), HttpContext.GetOrigin(), ct));

    private ObjectResult ToResponse(CustomerResult result) =>
        result.Customer is { } customer ? Ok(customer) : ApiProblem.Result(HttpContext, result.Error!);
}

public sealed class UpdateCustomerRequest : CustomerProfileInput
{
    /// <summary>The version that was read before the change.</summary>
    [Required]
    public uint? Version { get; init; }
}
