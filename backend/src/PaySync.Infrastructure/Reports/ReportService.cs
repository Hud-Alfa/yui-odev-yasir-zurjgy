using System.Data;
using Microsoft.EntityFrameworkCore;
using PaySync.Application.Accounts;
using PaySync.Application.Reports;
using PaySync.Domain.Common;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Payments;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Reports;

// SQL metinleri sabittir, girdi yalnızca parametredir. {0} = from ve {1} = to, DateOnly.DayNumber olarak:
// Npgsql, DateOnly'nin en küçük ve en büyük değerini -infinity ve infinity yapar.
internal sealed class ReportService(PaySyncDbContext db, IAccountService accounts) : IReportService
{
    // Takvim hesabı yalnızca PostgreSQL'dedir: tek saat dilimi verisi kullanılır, .NET'in tarih sınırları taşmaz.
    // date, oturumun saat dilimiyle timestamptz olmasın diye önce timestamp'e çevrilir.
    private const string From = "(date '0001-01-01' + {0})::timestamp";
    private const string To = "(date '0001-01-01' + {1})::timestamp";
    private const string Start = $"{From} AT TIME ZONE 'Europe/Istanbul'";
    private const string End = $"{To} AT TIME ZONE 'Europe/Istanbul'";

    // Toplam metin olarak okunur, çünkü decimal'e sığmayabilir. round, 0'a da iki ondalık verir.
    private const string SumWhere = "round(coalesce(sum(amount) FILTER (WHERE ";
    private const string AsText = "), 0), 2)::text";

    // posted_at hesap içinde geriye gitmez (K16): bu sırada ilk satır en yüksek sürümlüdür ve
    // (account_id, posted_at) indeksinden bulunur.
    private const string LastEntry =
        "SELECT balance_after, account_version FROM ledger_entries WHERE account_id = {2}";

    private const string LatestFirst = "ORDER BY posted_at DESC, account_version DESC LIMIT 1";

    // Aralıkta hareket yoksa to'dan önceki son satır açılış satırıdır.
    private const string AccountSummarySql =
        $$"""
        SELECT coalesce(opening.balance_after, 0) AS "OpeningBalance",
            coalesce(opening.account_version, 0) AS "OpeningVersion",
            coalesce(closing.balance_after, 0) AS "ClosingBalance",
            coalesce(closing.account_version, 0) AS "ClosingVersion",
            totals.*
        FROM (
            SELECT {{SumWhere}}direction = 'Credit'{{AsText}} AS "In", {{SumWhere}}direction = 'Debit'{{AsText}} AS "Out"
            FROM ledger_entries
            WHERE account_id = {2} AND posted_at >= {{Start}} AND posted_at < {{End}}) totals
        LEFT JOIN ({{LastEntry}} AND posted_at < {{Start}} {{LatestFirst}}) opening ON true
        LEFT JOIN ({{LastEntry}} AND posted_at < {{End}} {{LatestFirst}}) closing ON true
        """;

    private const string Totals =
        $"""
        {SumWhere}type = 'Deposit'{AsText} AS "In",
            {SumWhere}type = 'Withdrawal'{AsText} AS "Out",
            {SumWhere}type = 'Transfer'{AsText} AS "InternalTransfers"
        """;

    // İşlemin iki defter satırından yalnızca biri sayılır: yüklemede giriş, diğerlerinde çıkış satırı.
    private const string Postings =
        $$"""
        FROM (
            SELECT t.type, e.amount, e.posted_at
            FROM ledger_entries e JOIN transactions t ON t.id = e.transaction_id
            WHERE e.posted_at >= {{Start}} AND e.posted_at < {{End}}
                AND e.direction = CASE t.type WHEN 'Deposit' THEN 'Credit' ELSE 'Debit' END) postings
        """;

    private const string TotalsSql = $"SELECT {Totals} {Postings}";

    // {2} = date_trunc birimi. from = to iken de dönem başı to'dan önce olabilir, bu yüzden aralık ayrıca kontrol edilir.
    private const string PeriodsSql =
        $$"""
        SELECT period::date AS "PeriodStart",
            coalesce("In", '0.00') AS "In",
            coalesce("Out", '0.00') AS "Out",
            coalesce("InternalTransfers", '0.00') AS "InternalTransfers",
            coalesce("Count", 0) AS "Count"
        FROM generate_series(
            date_trunc({2}, {{From}}), {{To}} - interval '1 day', ('1 ' || {2})::interval) period
        LEFT JOIN (
            SELECT date_trunc({2}, posted_at AT TIME ZONE 'Europe/Istanbul') AS period, count(*) AS "Count",
                {{Totals}} {{Postings}}
            GROUP BY 1) totals USING (period)
        WHERE {0} < {1}
        ORDER BY period
        """;

    private const string CreatedSql =
        $"SELECT * FROM transactions WHERE created_at >= {Start} AND created_at < {End}";

    public async Task<AccountMovementsResult> GetMovementsAsync(
        Guid accountId, Guid? scope, ReportRange range, string? cursor, int limit, CancellationToken ct)
    {
        if (await accounts.FindAsync(accountId, scope, ct) is null)
        {
            return new AccountMovementsResult(null, ErrorCodes.NotFound);
        }

        var after = 0L;
        if (cursor is not null && !MovementCursor.TryDecode(cursor, accountId, range, out after))
        {
            return new AccountMovementsResult(null, ErrorCodes.InvalidCursor);
        }

        // İki sorgu da aynı anlık görüntüyü okur. Yazma olmadığı için COMMIT gerekmez.
        await using var snapshot = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        await db.Database.ExecuteSqlAsync($"SET TRANSACTION READ ONLY", ct);
        var summary = (await db.Database
            .SqlQueryRaw<AccountSummary>(AccountSummarySql, range.From.DayNumber, range.To.DayNumber, accountId)
            .ToListAsync(ct)).Single();

        // Zaman aralığı kesintisiz bir sürüm aralığıdır (K16); sayfa, aralığın dışını taramadan okunur.
        var from = Math.Max(after, summary.OpeningVersion);
        var page = db.LedgerEntries
            .Where(e => e.AccountId == accountId
                && e.AccountVersion > from && e.AccountVersion <= summary.ClosingVersion)
            .OrderBy(e => e.AccountVersion)
            .Take(limit + 1);
        var rows = await db.ReadDetailsAsync(
            page.Join(db.Transactions, e => e.TransactionId, t => t.Id, (_, t) => t), scope, accountId, ct);
        var items = rows.Take(limit).Select(r => new AccountMovement(r.Details, r.Entry!)).ToList();
        return new AccountMovementsResult(new AccountMovements(
            summary.OpeningBalance,
            summary.In,
            summary.Out,
            summary.ClosingBalance,
            items,
            rows.Count > limit
                ? MovementCursor.Encode(items[^1].Entry.AccountVersion!.Value, accountId, range)
                : null));
    }

    public async Task<MoneyTotals> GetTotalsAsync(ReportRange range, CancellationToken ct) =>
        (await db.Database
            .SqlQueryRaw<MoneyTotals>(TotalsSql, range.From.DayNumber, range.To.DayNumber)
            .ToListAsync(ct)).Single();

    public async Task<IReadOnlyList<PeriodTotals>> GetPeriodsAsync(
        ReportRange range, ReportGranularity granularity, CancellationToken ct)
    {
        var unit = granularity switch
        {
            ReportGranularity.Daily => "day",
            ReportGranularity.Weekly => "week",
            ReportGranularity.Monthly => "month",
            _ => throw new ArgumentOutOfRangeException(nameof(granularity)),
        };
        return await db.Database
            .SqlQueryRaw<PeriodTotals>(PeriodsSql, range.From.DayNumber, range.To.DayNumber, unit)
            .ToListAsync(ct);
    }

    public async Task<TransactionStats> GetStatsAsync(ReportRange range, TransactionType? type, CancellationToken ct)
    {
        var transactions = db.Transactions.FromSqlRaw(CreatedSql, range.From.DayNumber, range.To.DayNumber);
        if (type is not null)
        {
            transactions = transactions.Where(t => t.Type == type);
        }

        var counts = await transactions
            .GroupBy(t => t.Status)
            .Select(g => new { g.Key, Count = g.LongCount() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return new TransactionStats(
            counts.GetValueOrDefault(TransactionStatus.Pending),
            counts.GetValueOrDefault(TransactionStatus.Succeeded),
            counts.GetValueOrDefault(TransactionStatus.Failed));
    }

    private sealed record AccountSummary(
        decimal OpeningBalance, long OpeningVersion, decimal ClosingBalance, long ClosingVersion, string In, string Out);
}
