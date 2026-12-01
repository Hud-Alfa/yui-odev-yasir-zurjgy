using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Mime;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using PaySync.Api.Auth;
using PaySync.Api.Common;
using PaySync.Api.Payments;
using PaySync.Application.Common;
using PaySync.Application.Reports;
using PaySync.Domain.Common;
using PaySync.Domain.Payments;
using PaySync.Domain.Users;

namespace PaySync.Api.Reports;

[ApiController]
[Route("api/v1/reports")]
[Tags("Reports")]
[ProblemResponse(StatusCodes.Status401Unauthorized, ErrorCodes.Unauthenticated,
    "the token or its session is missing or not valid.")]
[ProblemResponse(StatusCodes.Status422UnprocessableEntity, ErrorCodes.ReportRangeTooLarge,
    "the range has too many days, by default more than 366.")]
[ProblemResponse(StatusCodes.Status500InternalServerError, ErrorCodes.InternalError, "unexpected error.")]
[ProblemResponse(StatusCodes.Status503ServiceUnavailable, ErrorCodes.TemporarilyUnavailable,
    "temporary database problem.")]
public sealed class ReportsController(IReportService reports, IOptions<LimitOptions> limits) : ControllerBase
{
    private const string DatePattern = "[0-9]{4}-[0-9]{2}-[0-9]{2}";
    private const string FromHelp = "The first day, in Europe/Istanbul. Included.";
    private const string ToHelp = "The day after the last day, in Europe/Istanbul. Not included.";
    private const string InvalidParameter = "a parameter is missing, not valid, empty or repeated.";
    private const string AdminsOnly = "only admins can read this report.";

    private const string PostedHelp =
        " The day is when the money was posted. transaction-stats uses the creation time, so its numbers for "
        + "the same day can differ.";

    [HttpGet("accounts/{id}/movements")]
    [EndpointSummary("Report the balances, totals and movements of an account, page by page")]
    [EndpointDescription(
        "openingBalance + in - out = closingBalance. These four cover the whole range on every page. Pages do not "
        + "share a snapshot, so the totals can change between requests. The movements are sorted by accountVersion.")]
    [ProducesResponseType<AccountMovementsResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json,
        Description = "The last page has no nextCursor.")]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed + ", " + ErrorCodes.InvalidCursor,
        InvalidParameter + " With INVALID_CURSOR the cursor is not valid, or belongs to another account, range or list.")]
    [ProblemResponse(StatusCodes.Status404NotFound, ErrorCodes.NotFound, "not found, or not your own account.")]
    public async Task<IActionResult> GetMovements(
        Guid id,
        [FromQuery, Required, RegularExpression(DatePattern), Description(FromHelp)] string? from,
        [FromQuery, Required, RegularExpression(DatePattern), Description(ToHelp)] string? to,
        [FromQuery, Description("The nextCursor of the previous page. Keep from and to, limit may change.")]
        string? cursor,
        CancellationToken ct,
        [FromQuery, Range(1, 100)] int limit = 20)
    {
        this.RequireSingleValues(nameof(limit));
        if (CheckRange(from, to, out var range) is { } problem)
        {
            return problem;
        }

        cursor = this.ReadCursor();
        var result = await reports.GetMovementsAsync(id, User.GetCustomerScope(), range, cursor, limit, ct);
        return result.Movements is { } movements
            ? Ok(AccountMovementsResponse.From(movements))
            : ApiProblem.Result(HttpContext, result.Error!);
    }

    [HttpGet("summary")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [EndpointSummary("Report the money that came in, went out and moved between accounts")]
    [EndpointDescription(
        "Deposits are in, withdrawals are out, and a transfer is only in internalTransfers, once." + PostedHelp)]
    [ProducesResponseType<MoneyTotals>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, InvalidParameter)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, AdminsOnly)]
    public async Task<IActionResult> GetSummary(
        [FromQuery, Required, RegularExpression(DatePattern), Description(FromHelp)] string? from,
        [FromQuery, Required, RegularExpression(DatePattern), Description(ToHelp)] string? to,
        CancellationToken ct) =>
        CheckRange(from, to, out var range) ?? Ok(await reports.GetTotalsAsync(range, ct));

    [HttpGet("periods")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [EndpointSummary("Report the same totals for each day, week or month")]
    [EndpointDescription(
        "Weeks start on Monday. Periods without money are 0. Only the chosen days are counted, so the first and the "
        + "last period can be partial, and the first periodStart can be before from. count is the number of "
        + "succeeded transactions." + PostedHelp)]
    [ProducesResponseType<IEnumerable<PeriodTotals>>(StatusCodes.Status200OK, MediaTypeNames.Application.Json)]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, InvalidParameter)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, AdminsOnly)]
    public async Task<IActionResult> GetPeriods(
        [FromQuery, Required, RegularExpression(DatePattern), Description(FromHelp)] string? from,
        [FromQuery, Required, RegularExpression(DatePattern), Description(ToHelp)] string? to,
        [FromQuery, BindRequired, EnumName] ReportGranularity granularity,
        CancellationToken ct)
    {
        this.RequireSingleValues(nameof(granularity));
        return CheckRange(from, to, out var range) ?? Ok(await reports.GetPeriodsAsync(range, granularity, ct));
    }

    [HttpGet("transaction-stats")]
    [Authorize(Roles = nameof(UserRole.Admin))]
    [EndpointSummary("Count the pending, succeeded and failed transactions")]
    [EndpointDescription(
        "The day is when the transaction was created. summary and periods use the time when the money was posted, so "
        + "their numbers for the same day can differ. successRate is succeeded / (succeeded + failed), a number from "
        + "0 to 1 that is rounded half up to 4 decimals.")]
    [ProducesResponseType<TransactionStatsResponse>(StatusCodes.Status200OK, MediaTypeNames.Application.Json,
        Description = "Without succeeded and failed transactions there is no successRate.")]
    [ProblemResponse(StatusCodes.Status400BadRequest, ErrorCodes.ValidationFailed, InvalidParameter)]
    [ProblemResponse(StatusCodes.Status403Forbidden, ErrorCodes.Forbidden, AdminsOnly)]
    public async Task<IActionResult> GetTransactionStats(
        [FromQuery, Required, RegularExpression(DatePattern), Description(FromHelp)] string? from,
        [FromQuery, Required, RegularExpression(DatePattern), Description(ToHelp)] string? to,
        [FromQuery, EnumName] TransactionType? type,
        CancellationToken ct)
    {
        this.RequireSingleValues(nameof(type));
        return CheckRange(from, to, out var range)
            ?? Ok(TransactionStatsResponse.From(await reports.GetStatsAsync(range, type, ct)));
    }

    // Diğer parametrelerin hatalarını da döndürür; null ise istek geçerlidir.
    private ObjectResult? CheckRange(string? from, string? to, out ReportRange range)
    {
        this.RequireSingleValues(nameof(from), nameof(to));
        range = new ReportRange(ParseDate(from, nameof(from)), ParseDate(to, nameof(to)));
        if (ModelState.IsValid && range.From > range.To)
        {
            ModelState.AddModelError(nameof(to), "The end must not be before the start.");
        }

        if (!ModelState.IsValid)
        {
            return ApiProblem.ValidationResult(HttpContext, ModelState);
        }

        return range.To.DayNumber - range.From.DayNumber > limits.Value.MaxReportDays
            ? ApiProblem.Result(HttpContext, ErrorCodes.ReportRangeTooLarge)
            : null;
    }

    // Desen, var olmayan günü elemez.
    private DateOnly ParseDate(string? text, string name)
    {
        if (!DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            ModelState.AddModelError(name, "The value must be a valid date.");
        }

        return date;
    }
}

/// <summary>Bakiyeler ve toplamlar sayfanın değil, bütün aralığındır.</summary>
public sealed record AccountMovementsResponse(
    string OpeningBalance,
    string In,
    string Out,
    string ClosingBalance,
    IEnumerable<MovementResponse> Items,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NextCursor = null)
{
    internal static AccountMovementsResponse From(AccountMovements movements) => new(
        AmountText.Format(movements.OpeningBalance),
        movements.In,
        movements.Out,
        AmountText.Format(movements.ClosingBalance),
        movements.Items.Select(MovementResponse.From),
        movements.NextCursor);
}

/// <summary>Sürüm, yön ve bakiye raporlanan hesabındır.</summary>
public sealed record MovementResponse(
    long AccountVersion,
    string Reference,
    TransactionType Type,
    LedgerDirection Direction,
    string Amount,
    string Currency,
    string BalanceAfter,
    DateTimeOffset PostedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Description = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransactionAccountResponse? SourceAccount = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TransactionAccountResponse? DestinationAccount = null)
{
    internal static MovementResponse From(AccountMovement movement)
    {
        var (transaction, source, destination) = movement.Details;
        return new(
            movement.Entry.AccountVersion!.Value,
            transaction.ReferenceNumber,
            transaction.Type,
            movement.Entry.Direction,
            AmountText.Format(movement.Entry.Amount),
            transaction.Currency,
            AmountText.Format(movement.Entry.BalanceAfter!.Value),
            movement.Entry.PostedAt,
            transaction.Description,
            TransactionAccountResponse.From(source),
            TransactionAccountResponse.From(destination));
    }
}

public sealed record TransactionStatsResponse(
    long Pending,
    long Succeeded,
    long Failed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] decimal? SuccessRate = null)
{
    internal static TransactionStatsResponse From(TransactionStats stats) =>
        new(stats.Pending, stats.Succeeded, stats.Failed, stats.SuccessRate);
}
