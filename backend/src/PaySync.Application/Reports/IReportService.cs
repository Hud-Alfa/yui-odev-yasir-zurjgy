using PaySync.Application.Payments;
using PaySync.Domain.Payments;

namespace PaySync.Application.Reports;

// Para raporlarının kaynağı defterdir (posted_at), istatistiğinki işlemlerdir (created_at).
public interface IReportService
{
    /// <summary>scope, görüntüleyen müşteridir; admin için null. Göremediği hesap yokmuş gibi görünür.</summary>
    Task<AccountMovementsResult> GetMovementsAsync(
        Guid accountId, Guid? scope, ReportRange range, string? cursor, int limit, CancellationToken ct);

    Task<MoneyTotals> GetTotalsAsync(ReportRange range, CancellationToken ct);

    Task<IReadOnlyList<PeriodTotals>> GetPeriodsAsync(
        ReportRange range, ReportGranularity granularity, CancellationToken ct);

    Task<TransactionStats> GetStatsAsync(ReportRange range, TransactionType? type, CancellationToken ct);
}

/// <summary>Europe/Istanbul günleri. From dahil, To hariçtir.</summary>
public sealed record ReportRange(DateOnly From, DateOnly To);

public enum ReportGranularity
{
    Daily,
    Weekly,
    Monthly,
}

public sealed record AccountMovementsResult(AccountMovements? Movements, string? Error = null);

// Toplamlar decimal'e sığmayabilir; veritabanının iki ondalıklı metniyle taşınır.
public sealed record AccountMovements(
    decimal OpeningBalance,
    string In,
    string Out,
    decimal ClosingBalance,
    IReadOnlyList<AccountMovement> Items,
    string? NextCursor);

/// <summary>Entry, raporlanan hesabın satırıdır.</summary>
public sealed record AccountMovement(TransactionDetails Details, LedgerEntry Entry);

public sealed record MoneyTotals(string In, string Out, string InternalTransfers);

/// <summary>PeriodStart takvim döneminin ilk günüdür, seçilen aralıktan önce olabilir.</summary>
public sealed record PeriodTotals(DateOnly PeriodStart, string In, string Out, string InternalTransfers, long Count);

public sealed record TransactionStats(long Pending, long Succeeded, long Failed)
{
    /// <summary>Sonuçlanan işlem yoksa null.</summary>
    public decimal? SuccessRate => Succeeded + Failed == 0
        ? null
        : decimal.Round((decimal)Succeeded / (Succeeded + Failed), 4, MidpointRounding.AwayFromZero);
}
