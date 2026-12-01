using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mime;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Application.Payments;
using PaySync.Domain.Common;
using PaySync.Domain.Payments;

namespace PaySync.Api.Payments;

[ApiController]
[Route("api/v1")]
[Tags("Transactions")]
[ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated,
    "the token or its session is missing or not valid.")]
[ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
[ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
    "temporary database problem.")]
public sealed class TransactionsController(ITransactionHistory history) : ControllerBase
{
    private const string InstantPattern =
        @"[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(\.[0-9]{1,6})?(Z|[+-][0-9]{2}:[0-9]{2})";

    private const string InstantHelp = "An instant with its UTC offset. Send the plus sign as %2B. ";
    private const string NewestFirst = "-createdAt";

    private HistoryViewer Viewer => new(User.GetUserId(), User.GetCustomerScope());

    [HttpGet("accounts/{id}/transactions")]
    [EndpointSummary("List the transactions of an account, page by page")]
    [ProducesResponseType<TransactionPage>(StatusCodes.Status200OK, MediaTypeNames.Application.Json,
        Description = "The last page has no nextCursor.")]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed + ", " + ErrorCodes.InvalidCursor,
        "a parameter is not valid, empty or repeated. With INVALID_CURSOR the cursor is not valid, or belongs to "
        + "another account, filter or sort.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "not found, or not your own account.")]
    public async Task<IActionResult> List(
        Guid id,
        [FromQuery, RegularExpression(InstantPattern), Description(InstantHelp + "Included.")] string? from,
        [FromQuery, RegularExpression(InstantPattern), Description(InstantHelp + "Not included.")] string? to,
        [FromQuery, EnumName] TransactionType? type,
        [FromQuery, RegularExpression(AmountText.Pattern), Description("Included.")] string? minAmount,
        [FromQuery, RegularExpression(AmountText.Pattern), Description("Included.")] string? maxAmount,
        [FromQuery, Description("The nextCursor of the previous page. Keep the filters and the sort, limit may change.")]
        string? cursor,
        CancellationToken ct,
        [FromQuery, RegularExpression("-?(createdAt|amount)"),
            Description("Descending with a minus sign. Ties are sorted by id in the same direction.")]
        string sort = NewestFirst,
        [FromQuery, Range(1, 100)] int limit = 20)
    {
        // Binder boş değeri yok sayar, tekrarın ilkini alır; filtre sessizce genişlerdi.
        string[] names =
        [
            nameof(from), nameof(to), nameof(type), nameof(minAmount), nameof(maxAmount), nameof(sort),
            nameof(limit),
        ];
        foreach (var name in names)
        {
            if (Request.Query.TryGetValue(name, out var values)
                && (values.Count != 1 || string.IsNullOrWhiteSpace(values[0])))
            {
                ModelState.AddModelError(name, "The parameter must have exactly one value.");
            }
        }

        // Boş veya tekrarlanan cursor da geçersiz cursor'dır.
        if (Request.Query.TryGetValue(nameof(cursor), out var sent))
        {
            cursor = sent.ToString();
        }

        var fromInstant = ParseInstant(from, nameof(from));
        var toInstant = ParseInstant(to, nameof(to));
        if (fromInstant > toInstant)
        {
            ModelState.AddModelError(nameof(to), "The end must not be before the start.");
        }

        decimal? min = minAmount is null ? null : AmountText.Parse(minAmount);
        decimal? max = maxAmount is null ? null : AmountText.Parse(maxAmount);
        if (min > max)
        {
            ModelState.AddModelError(nameof(maxAmount), "The maximum must not be below the minimum.");
        }

        if (!ModelState.IsValid)
        {
            return ApiProblem.ValidationResult(HttpContext, ModelState);
        }

        var filter = new HistoryFilter(
            fromInstant,
            toInstant,
            type,
            min,
            max,
            ByAmount: sort.EndsWith("amount", StringComparison.Ordinal),
            Ascending: !sort.StartsWith('-'));
        var result = await history.ListAsync(Viewer, id, filter, cursor, limit, ct);
        return result.Items is { } items
            ? Ok(new TransactionPage(items.Select(AccountTransactionResponse.From), result.NextCursor))
            : ApiProblem.Result(HttpContext, result.Error!);
    }

    [HttpGet("transactions/{reference}")]
    [EndpointSummary("Get a transaction by its number")]
    [ProducesResponseType<TransactionResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, "the request is not valid.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound,
        "not found, or you neither started it nor received its money as a completed transfer.")]
    public async Task<IActionResult> Get(string reference, CancellationToken ct) =>
        await history.FindAsync(Viewer, reference, ct) is { } details
            ? Ok(TransactionResponse.From(details))
            : ApiProblem.Result(HttpContext, ErrorCodes.NotFound);

    // Desen, var olmayan günü ve UTC'de takvim dışına taşan anı elemez.
    private DateTimeOffset? ParseInstant(string? text, string name)
    {
        if (text is null)
        {
            return null;
        }

        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
        {
            return instant.ToUniversalTime();
        }

        ModelState.AddModelError(name, "The value must be a valid instant.");
        return null;
    }
}

public sealed record TransactionPage(
    IEnumerable<AccountTransactionResponse> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NextCursor = null);

/// <summary>Yön ve bakiye listelenen hesabındır; bakiye yalnızca başarılı işlemde vardır.</summary>
public sealed record AccountTransactionResponse(
    string Reference,
    TransactionType Type,
    TransactionStatus Status,
    LedgerDirection Direction,
    string Amount,
    string Currency,
    DateTimeOffset CreatedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? BalanceAfter = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransactionAccountResponse? SourceAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransactionAccountResponse? DestinationAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? CompletedAt = null)
{
    internal static AccountTransactionResponse From(HistoryItem item)
    {
        var transaction = TransactionResponse.From(item.Details);
        return new(
            transaction.Reference,
            transaction.Type,
            transaction.Status,
            item.Direction,
            transaction.Amount,
            transaction.Currency,
            transaction.CreatedAt,
            AmountText.Format(item.BalanceAfter),
            transaction.Description,
            transaction.SourceAccount,
            transaction.DestinationAccount,
            transaction.CompletedAt);
    }
}
