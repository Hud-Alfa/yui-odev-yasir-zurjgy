using System.ComponentModel.DataAnnotations;
using System.Net.Mime;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Application.Payments;
using PaySync.Domain.Common;
using PaySync.Domain.Payments;
using PaySync.Domain.Users;

namespace PaySync.Api.Payments;

[ApiController]
[Route("api/v1")]
[Tags("Payments")]
[Authorize(Roles = nameof(UserRole.Customer))]
[EnableRateLimiting(RateLimits.PerUser)]
[ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated,
    "the token or its session is missing or not valid.")]
[ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, "only customers can make payments.")]
[ProblemResponse(StatusCodes.Status408RequestTimeout, ErrorCodes.ValidationFailed, "the body was sent too slowly.")]
[ProblemResponse(StatusCodes.Status413PayloadTooLarge, ErrorCodes.ValidationFailed, "the body is too large.")]
[ProblemResponse(StatusCodes.Status415UnsupportedMediaType, ErrorCodes.ValidationFailed, "the body is not JSON.")]
[ProblemResponse(StatusCodes.Status429TooManyRequests, ErrorCodes.RateLimited,
    "retry after the seconds in Retry-After.")]
public sealed class PaymentsController(IPaymentService payments) : ControllerBase
{
    internal const string IdempotencyKeyHeader = "Idempotency-Key";

    private const int MaxIdempotencyKeyLength = 64;
    private const string PendingRetryAfterSeconds = "5";

    private const string PreparedErrors =
        ErrorCodes.CustomerNotActive + ", " + ErrorCodes.AccountPassive + ", " + ErrorCodes.AccountClosed;

    private const string RecordedErrors =
        PreparedErrors + ", " + ErrorCodes.TransactionLimitExceeded + ", " + ErrorCodes.BalanceLimitExceeded + ", "
        + ErrorCodes.ProcessingTimeout;

    private const string IntegrityErrors = ErrorCodes.InternalError + ", " + ErrorCodes.IntegrityCheckFailed;

    private PaymentCaller Caller => new(User.GetUserId(), User.GetCustomerId(), HttpContext.GetOrigin());

    [HttpPost("accounts/{id}/deposits")]
    [EndpointSummary("Deposit money into your account")]
    [ProducesResponseType<TransactionResponse>(StatusCodes.Status201Created, MediaTypeNames.Application.Json,
        Description = "The deposit succeeded. Repeating the request with its key gives the same result.")]
    [ProblemResponse(StatusCodes.Status400BadRequest,
        ErrorCodes.ValidationFailed + ", " + ErrorCodes.IdempotencyKeyRequired + ", "
        + ErrorCodes.IdempotencyKeyInvalid,
        "the request, for example an amount above the system limit, or the key is not valid. Nothing was recorded.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "not found, or not your own account.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.TransactionInProgress,
        "the same request is still being processed. Repeat it after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity,
        RecordedErrors + ", " + ErrorCodes.IdempotencyKeyReused,
        "the deposit failed and is recorded. With IDEMPOTENCY_KEY_REUSED the key belongs to another request, "
        + "and nothing new was recorded.")]
    [ProblemResponse(StatusCodes.Status500InternalServerError, IntegrityErrors,
        "unexpected error, or the stored details do not match.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem, and the outcome may be unknown. Repeat only with the same key.")]
    public async Task<IActionResult> Deposit(
        Guid id,
        DepositRequest request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(idempotencyKey))
        {
            return ApiProblem.Result(
                HttpContext, StatusCodes.Status400BadRequest, ErrorCodes.IdempotencyKeyRequired);
        }

        // Binder, tekrarlanan header'ları virgülle birleştirir.
        if (Request.Headers[IdempotencyKeyHeader].Count > 1
            || idempotencyKey.Length > MaxIdempotencyKeyLength
            || idempotencyKey.Any(c => c is < '!' or > '~'))
        {
            return ApiProblem.Result(
                HttpContext, StatusCodes.Status400BadRequest, ErrorCodes.IdempotencyKeyInvalid);
        }

        return ToResult(await payments.DepositAsync(Caller, request.ToInput(id), idempotencyKey, ct));
    }

    [HttpPost("transfers/authorizations")]
    [EndpointSummary("Prepare a transfer, which moves no money until it is confirmed")]
    [ProducesResponseType<AuthorizationResponse>(StatusCodes.Status201Created, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed,
        "the request is not valid, for example an amount above your limit, or both accounts are the same.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound,
        "the source account was not found or is not your own.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity,
        PreparedErrors + ", " + ErrorCodes.RecipientUnavailable, "nothing was prepared.")]
    [ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem. It is safe to prepare again.")]
    public Task<IActionResult> PrepareTransfer(TransferRequest request, CancellationToken ct) =>
        PrepareAsync(request.ToInput(request.SourceAccountId!.Value), request.DestinationAccountNumber, ct);

    [HttpPost("withdrawals/authorizations")]
    [EndpointSummary("Prepare a withdrawal, which moves no money until it is confirmed")]
    [ProducesResponseType<AuthorizationResponse>(StatusCodes.Status201Created, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed,
        "the request is not valid, for example an amount above your limit.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound,
        "the source account was not found or is not your own.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity, PreparedErrors, "nothing was prepared.")]
    [ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "temporary database problem. It is safe to prepare again.")]
    public Task<IActionResult> PrepareWithdrawal(WithdrawalRequest request, CancellationToken ct) =>
        PrepareAsync(request.ToInput(request.SourceAccountId!.Value), recipientAccountNumber: null, ct);

    // Token yok: başlamış onay, istemci bağlantıyı kesse de biter.
    [HttpPost("payment-authorizations/{id}/confirm")]
    [EndpointSummary("Confirm a prepared transfer or withdrawal with the PIN")]
    [ProducesResponseType<TransactionResponse>(StatusCodes.Status201Created, MediaTypeNames.Application.Json,
        Description = "The payment succeeded. Repeating the request gives the same result.")]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "not found, or not your own.")]
    [ProblemResponse(StatusCodes.Status409Conflict, ErrorCodes.TransactionInProgress,
        "the same confirmation is still being processed. Repeat it after the seconds in Retry-After.")]
    [ProblemResponse(StatusCodes.Status422UnprocessableEntity,
        ErrorCodes.AuthorizationMismatch + ", " + ErrorCodes.AuthorizationExpired + ", " + ErrorCodes.PinNotSet + ", "
        + ErrorCodes.PinLocked + ", " + ErrorCodes.PinIncorrect + ", " + RecordedErrors + ", "
        + ErrorCodes.InsufficientFunds,
        "with transactionReference the payment failed and is recorded. Without it nothing was recorded, and the "
        + "wrong PIN that locks it is answered with PIN_LOCKED.")]
    [ProblemResponse(StatusCodes.Status500InternalServerError, IntegrityErrors,
        "unexpected error, or the stored details do not match.")]
    [ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
        "the key of the PIN is not configured, and the attempt was not counted. Or a temporary database problem, "
        + "and the outcome may be unknown: only this authorization may be confirmed again, never automatically.")]
    public async Task<IActionResult> Confirm(Guid id, ConfirmRequest request) =>
        ToResult(await payments.ConfirmAsync(
            Caller, id, request.Pin, Convert.FromHexString(request.DetailsHash)));

    private async Task<IActionResult> PrepareAsync(
        PaymentInput input, string? recipientAccountNumber, CancellationToken ct)
    {
        var result = await payments.PrepareAsync(Caller, input, recipientAccountNumber, ct);
        if (result.Payment is { } payment)
        {
            return StatusCode(StatusCodes.Status201Created, AuthorizationResponse.From(payment));
        }

        return result.InvalidField is { } field
            ? InvalidResult(field)
            : ApiProblem.Result(HttpContext, result.Error!);
    }

    private IActionResult ToResult(PaymentResult result)
    {
        if (result.Transaction is { } details)
        {
            return Created(
                $"/api/v1/transactions/{details.Transaction.ReferenceNumber}", TransactionResponse.From(details));
        }

        if (result.InvalidField is { } field)
        {
            return InvalidResult(field);
        }

        if (result.RemainingAttempts is { } remainingAttempts)
        {
            return ApiProblem.PinIncorrectResult(HttpContext, remainingAttempts);
        }

        if (result.Error == ErrorCodes.TransactionInProgress)
        {
            Response.Headers.RetryAfter = PendingRetryAfterSeconds;
        }

        return ApiProblem.Result(HttpContext, result.Error!, result.Reference);
    }

    private ObjectResult InvalidResult(PaymentField field)
    {
        ModelState.AddModelError(
            JsonNamingPolicy.CamelCase.ConvertName(field.ToString()),
            field switch
            {
                PaymentField.Amount => "The amount must be above 0 and not above the limit.",
                PaymentField.Description => "The description is too long or is not valid text.",
                _ => "The accounts must be different.",
            });
        return ApiProblem.ValidationResult(HttpContext, ModelState);
    }
}

public class DepositRequest
{
    [Required]
    [RegularExpression(AmountText.Pattern)]
    public string Amount { get; init; } = "";

    [Required]
    [AllowedValues("TRY")]
    public string Currency { get; init; } = "";

    /// <summary>Uzunluğu normalize edildikten sonra kontrol edilir.</summary>
    [RegularExpression(TextInput.NoControlCharacters)]
    public string? Description { get; init; }

    internal PaymentInput ToInput(Guid accountId) =>
        new(accountId, AmountText.Parse(Amount), Currency, Description);
}

public class WithdrawalRequest : DepositRequest
{
    [Required]
    public Guid? SourceAccountId { get; init; }
}

public sealed class TransferRequest : WithdrawalRequest
{
    [Required]
    [RegularExpression("[0-9]{12}")]
    public string DestinationAccountNumber { get; init; } = "";
}

public sealed class ConfirmRequest
{
    [Required]
    [RegularExpression("[0-9]{6}")]
    public string Pin { get; init; } = "";

    [Required]
    [RegularExpression("[0-9a-f]{64}")]
    public string DetailsHash { get; init; } = "";
}

/// <summary>Hesap numaraları tam, yalnızca alıcının adı maskelidir.</summary>
public sealed record AuthorizationResponse(
    Guid Id,
    TransactionType Type,
    string SourceAccount,
    string Amount,
    string Currency,
    string DetailsHash,
    DateTimeOffset ExpiresAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DestinationAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RecipientMaskedName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null)
{
    internal static AuthorizationResponse From(PreparedPayment payment) => new(
        payment.Authorization.Id,
        payment.Authorization.Type,
        payment.SourceAccountNumber,
        AmountText.Format(payment.Authorization.Amount),
        payment.Authorization.Currency,
        Convert.ToHexStringLower(payment.Authorization.DetailsHash),
        payment.Authorization.ExpiresAt,
        payment.DestinationAccountNumber,
        payment.Authorization.RecipientMaskedName,
        payment.Authorization.Description);
}

public sealed record TransactionResponse(
    string Reference,
    TransactionType Type,
    TransactionStatus Status,
    string Amount,
    string Currency,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransactionAccountResponse? SourceAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransactionAccountResponse? DestinationAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CompletedAt = null)
{
    internal static TransactionResponse From(TransactionDetails details) => new(
        details.Transaction.ReferenceNumber,
        details.Transaction.Type,
        details.Transaction.Status,
        AmountText.Format(details.Transaction.Amount),
        details.Transaction.Currency,
        details.Transaction.CreatedAt,
        details.Transaction.Description,
        TransactionAccountResponse.From(details.Source),
        TransactionAccountResponse.From(details.Destination),
        details.Transaction.CompletedAt);
}

/// <summary>Başkasının hesabında numara maskelidir ve maskeli ad vardır.</summary>
public sealed record TransactionAccountResponse(
    string AccountNumber,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MaskedName = null)
{
    internal static TransactionAccountResponse? From(TransactionAccount? account) =>
        account is null ? null : new(account.AccountNumber, account.MaskedName);
}
