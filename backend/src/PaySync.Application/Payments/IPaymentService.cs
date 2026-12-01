using PaySync.Application.Auditing;
using PaySync.Domain.Payments;

namespace PaySync.Application.Payments;

// Çağıran müşteridir; başkasının hesabı ve yetkilendirmesi yokmuş gibi görünür.
public interface IPaymentService
{
    /// <summary>Alıcı varsa transfer, yoksa çekme hazırlar. Para taşımaz, işlem oluşturmaz.</summary>
    Task<PrepareResult> PrepareAsync(
        PaymentCaller caller, PaymentInput input, string? recipientAccountNumber, CancellationToken ct);

    // Token almaz: istemci bağlantıyı keserek başlamış ödemeyi veya sayılmış yanlış PIN'i iptal edemez.
    Task<PaymentResult> ConfirmAsync(PaymentCaller caller, Guid authorizationId, string pin, byte[] detailsHash);

    /// <summary>Token yalnızca işlem kaydedilmeden önceki kontroller içindir.</summary>
    Task<PaymentResult> DepositAsync(
        PaymentCaller caller, PaymentInput input, string idempotencyKey, CancellationToken ct);
}

public sealed record PaymentCaller(Guid UserId, Guid CustomerId, RequestOrigin Origin);

/// <summary>Hesap çağıranındır: yüklemede hedef, diğerlerinde kaynak.</summary>
public sealed record PaymentInput(Guid AccountId, decimal Amount, string Currency, string? Description);

/// <summary>InvalidField yalnızca VALIDATION_FAILED ile doludur.</summary>
public sealed record PrepareResult(PreparedPayment? Payment, string? Error, PaymentField? InvalidField = null);

public sealed record PreparedPayment(
    PaymentAuthorization Authorization, string SourceAccountNumber, string? DestinationAccountNumber);

// Başarılı işlemde Transaction, hatada Error doludur. Kaydedilmiş işlemin hatasında numarası da vardır.
public sealed record PaymentResult(
    TransactionDetails? Transaction,
    string? Error = null,
    string? Reference = null,
    int? RemainingAttempts = null,
    PaymentField? InvalidField = null);

public sealed record TransactionDetails(
    Transaction Transaction, TransactionAccount? Source, TransactionAccount? Destination);

/// <summary>Başkasının hesabında numara maskelidir ve maskeli ad vardır.</summary>
public sealed record TransactionAccount(string AccountNumber, string? MaskedName = null);

public enum PaymentField
{
    Amount,
    Description,
    DestinationAccountNumber,
}
