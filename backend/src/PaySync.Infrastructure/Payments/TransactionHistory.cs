using Microsoft.EntityFrameworkCore;
using PaySync.Application.Accounts;
using PaySync.Application.Payments;
using PaySync.Domain.Accounts;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Payments;

internal sealed class TransactionHistory(PaySyncDbContext db, IAccountService accounts) : ITransactionHistory
{
    public async Task<HistoryResult> ListAsync(
        HistoryViewer viewer, Guid accountId, HistoryFilter filter, string? cursor, int limit, CancellationToken ct)
    {
        if (await accounts.FindAsync(accountId, viewer.CustomerId, ct) is null)
        {
            return new HistoryResult(null, Error: ErrorCodes.NotFound);
        }

        HistoryCursor? after = null;
        if (cursor is not null && !HistoryCursor.TryDecode(cursor, accountId, filter, out after))
        {
            return new HistoryResult(null, Error: ErrorCodes.InvalidCursor);
        }

        // Kaynak ve hedef hep farklıdır (CHECK), bu yüzden bir işlem yalnızca bir koldan gelir.
        var outgoing = db.Transactions.Where(t => t.SourceAccountId == accountId);
        var incoming = WhereIncomingVisible(
            db.Transactions.Where(t => t.DestinationAccountId == accountId), viewer);
        var rows = await ReadAsync(TakePage(SelectPage(outgoing).Concat(SelectPage(incoming))), viewer, accountId, ct);
        var items = rows.Take(limit)
            .Select(r => new HistoryItem(
                r.Details,
                r.Details.Transaction.SourceAccountId == accountId ? LedgerDirection.Debit : LedgerDirection.Credit,
                r.BalanceAfter))
            .ToList();
        return new HistoryResult(
            items,
            rows.Count > limit ? HistoryCursor.Encode(items[^1].Details.Transaction, accountId, filter) : null);

        // Sınır her kolda da vardır, yoksa yoğun hesabın bütün satırları birleştirilirdi.
        IQueryable<Transaction> SelectPage(IQueryable<Transaction> side) =>
            TakePage(WhereAfter(WhereMatches(side, filter), after, filter));

        IQueryable<Transaction> TakePage(IQueryable<Transaction> source) => Sort(source, filter).Take(limit + 1);
    }

    public async Task<TransactionDetails?> FindAsync(HistoryViewer viewer, string reference, CancellationToken ct)
    {
        if (!ReferenceNumber.IsValid(reference))
        {
            return null;
        }

        var found = db.Transactions.Where(t => t.ReferenceNumber == reference);
        if (viewer.CustomerId is not null)
        {
            var received = WhereIncomingVisible(found, viewer)
                .Where(t => db.Accounts.Any(
                    a => a.Id == t.DestinationAccountId && a.CustomerId == viewer.CustomerId));
            found = found.Where(t => t.InitiatedByUserId == viewer.UserId).Union(received);
        }

        return (await ReadAsync(found, viewer, accountId: null, ct)).SingleOrDefault()?.Details;
    }

    // Hedef hesabın sahibi, gönderenin bekleyen veya başarısız transferini görmez.
    private static IQueryable<Transaction> WhereIncomingVisible(
        IQueryable<Transaction> incoming, HistoryViewer viewer) =>
        viewer.CustomerId is null
            ? incoming
            : incoming.Where(t =>
                (t.Type == TransactionType.Transfer && t.Status == TransactionStatus.Succeeded)
                || (t.Type == TransactionType.Deposit && t.InitiatedByUserId == viewer.UserId));

    private static IQueryable<Transaction> WhereMatches(IQueryable<Transaction> source, HistoryFilter filter)
    {
        if (filter.From is { } from)
        {
            source = source.Where(t => t.CreatedAt >= from);
        }

        if (filter.To is { } to)
        {
            source = source.Where(t => t.CreatedAt < to);
        }

        if (filter.Type is { } type)
        {
            source = source.Where(t => t.Type == type);
        }

        if (filter.MinAmount is { } minAmount)
        {
            source = source.Where(t => t.Amount >= minAmount);
        }

        return filter.MaxAmount is { } maxAmount ? source.Where(t => t.Amount <= maxAmount) : source;
    }

    private static IQueryable<Transaction> Sort(IQueryable<Transaction> source, HistoryFilter filter) =>
        (filter.ByAmount, filter.Ascending) switch
        {
            (false, false) => source.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id),
            (false, true) => source.OrderBy(t => t.CreatedAt).ThenBy(t => t.Id),
            (true, false) => source.OrderByDescending(t => t.Amount).ThenByDescending(t => t.Id),
            (true, true) => source.OrderBy(t => t.Amount).ThenBy(t => t.Id),
        };

    // Satır karşılaştırması indeks koşulu olabilir ve uuid sırasını PostgreSQL'e bırakır.
    private static IQueryable<Transaction> WhereAfter(
        IQueryable<Transaction> source, HistoryCursor? after, HistoryFilter filter)
    {
        if (after is null)
        {
            return source;
        }

        var id = after.Id;
        if (filter.ByAmount)
        {
            var amount = after.Amount;
            return filter.Ascending
                ? source.Where(t => EF.Functions.GreaterThan(
                    ValueTuple.Create(t.Amount, t.Id), ValueTuple.Create(amount, id)))
                : source.Where(t => EF.Functions.LessThan(
                    ValueTuple.Create(t.Amount, t.Id), ValueTuple.Create(amount, id)));
        }

        var createdAt = after.CreatedAt;
        return filter.Ascending
            ? source.Where(t => EF.Functions.GreaterThan(
                ValueTuple.Create(t.CreatedAt, t.Id), ValueTuple.Create(createdAt, id)))
            : source.Where(t => EF.Functions.LessThan(
                ValueTuple.Create(t.CreatedAt, t.Id), ValueTuple.Create(createdAt, id)));
    }

    // Tek sorgu: durum ve bakiye aynı anlık görüntüden gelir. Sistem hesabı müşterisi olmadığı için eşleşmez.
    private async Task<List<Row>> ReadAsync(
        IQueryable<Transaction> transactions, HistoryViewer viewer, Guid? accountId, CancellationToken ct)
    {
        var owned =
            from account in db.Accounts
            join customer in db.Customers on account.CustomerId equals customer.Id
            select new { account, customer };
        var rows = await (
            from transaction in transactions
            join row in owned on transaction.SourceAccountId equals (Guid?)row.account.Id into sources
            from source in sources.DefaultIfEmpty()
            join row in owned on transaction.DestinationAccountId equals (Guid?)row.account.Id into destinations
            from destination in destinations.DefaultIfEmpty()
            join row in db.PaymentAuthorizations
                on transaction.AuthorizationId equals (Guid?)row.Id into authorizations
            from authorization in authorizations.DefaultIfEmpty()
            join row in db.LedgerEntries.Where(e => e.AccountId == accountId)
                on transaction.Id equals row.TransactionId into entries
            from entry in entries.DefaultIfEmpty()
            select new
            {
                transaction,
                SourceAccount = source.account,
                SourceOwner = source.customer,
                DestinationAccount = destination.account,
                DestinationOwner = destination.customer,
                authorization.RecipientMaskedName,
                entry.BalanceAfter,
            }).AsNoTracking().ToListAsync(ct);

        // Alıcının adı onaylanan addır; sonradan değişse de işlem aynı adı gösterir.
        return rows.ConvertAll(r => new Row(
            new TransactionDetails(
                r.transaction,
                View(r.SourceAccount, r.SourceOwner),
                View(r.DestinationAccount, r.DestinationOwner, r.RecipientMaskedName)),
            r.BalanceAfter));

        TransactionAccount? View(Account? account, Customer? owner, string? approvedName = null) =>
            account is null || owner is null
                ? null
                : AccountMask.View(
                    account.AccountNumber,
                    owner.Id,
                    viewer.CustomerId,
                    approvedName ?? AccountMask.MaskName(owner.FirstName, owner.LastName));
    }

    private sealed record Row(TransactionDetails Details, decimal? BalanceAfter);
}
