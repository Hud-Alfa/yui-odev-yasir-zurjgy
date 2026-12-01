using PaySync.Domain.Payments;

namespace PaySync.Application.Payments;

// Görüntüleyenin göremediği işlem ve hesap yokmuş gibi görünür, sistem hesabı da herkes için.
public interface ITransactionHistory
{
    Task<HistoryResult> ListAsync(
        HistoryViewer viewer, Guid accountId, HistoryFilter filter, string? cursor, int limit, CancellationToken ct);

    Task<TransactionDetails?> FindAsync(HistoryViewer viewer, string reference, CancellationToken ct);
}

/// <summary>CustomerId, admin için null; admin bütün işlemleri görür.</summary>
public sealed record HistoryViewer(Guid UserId, Guid? CustomerId);

/// <summary>Anlar UTC'dir. From ve tutar sınırları dahil, To hariçtir.</summary>
public sealed record HistoryFilter(
    DateTimeOffset? From,
    DateTimeOffset? To,
    TransactionType? Type,
    decimal? MinAmount,
    decimal? MaxAmount,
    bool ByAmount,
    bool Ascending);

public sealed record HistoryResult(IReadOnlyList<HistoryItem>? Items, string? NextCursor = null, string? Error = null);

/// <summary>BalanceAfter listelenen hesabındır ve yalnızca başarılı işlemde vardır.</summary>
public sealed record HistoryItem(TransactionDetails Details, LedgerDirection Direction, decimal? BalanceAfter);
