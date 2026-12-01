using PaySync.Application.Auditing;

namespace PaySync.Application.Auth;

/// <summary>İptal token'ı almaz: bağlantı kesmek parola sayımını engellememeli.</summary>
public interface IPinService
{
    Task<PinCodeResult> RequestCodeAsync(Guid userId, string password, RequestOrigin origin);

    /// <summary>PIN kurulduysa null, yoksa hata kodu.</summary>
    Task<string?> SetPinAsync(Guid userId, string password, string code, string pin, RequestOrigin origin);
}

public sealed record PinCodeResult(string? Error, TimeSpan? RetryAfter = null);
