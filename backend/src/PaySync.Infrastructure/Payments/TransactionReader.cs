using Microsoft.EntityFrameworkCore;
using PaySync.Application.Payments;
using PaySync.Domain.Accounts;
using PaySync.Domain.Customers;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Payments;

// Entry, okunan hesabın satırıdır.
internal sealed record TransactionRow(TransactionDetails Details, LedgerEntry? Entry);

internal static class TransactionReader
{
    // Tek sorgu: durum ve bakiye aynı anlık görüntüden gelir. Sistem hesabı müşterisi olmadığı için eşleşmez.
    public static async Task<List<TransactionRow>> ReadDetailsAsync(
        this PaySyncDbContext db,
        IQueryable<Transaction> transactions,
        Guid? viewerCustomerId,
        Guid? accountId,
        CancellationToken ct)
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
                entry,
            }).AsNoTracking().ToListAsync(ct);

        // Alıcının adı onaylanan addır; sonradan değişse de işlem aynı adı gösterir.
        return rows.ConvertAll(r => new TransactionRow(
            new TransactionDetails(
                r.transaction,
                View(r.SourceAccount, r.SourceOwner),
                View(r.DestinationAccount, r.DestinationOwner, r.RecipientMaskedName)),
            r.entry));

        TransactionAccount? View(Account? account, Customer? owner, string? approvedName = null) =>
            account is null || owner is null
                ? null
                : AccountMask.View(
                    account.AccountNumber,
                    owner.Id,
                    viewerCustomerId,
                    approvedName ?? AccountMask.MaskName(owner.FirstName, owner.LastName));
    }
}
