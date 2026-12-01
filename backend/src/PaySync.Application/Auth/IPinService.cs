using PaySync.Application.Auditing;

namespace PaySync.Application.Auth;

/// <summary>
/// Sets the PIN for the first time, or again after it was forgotten or locked. Both steps ask
/// for the password. Like login, they take no token. Only customers have a PIN.
/// </summary>
public interface IPinService
{
    /// <summary>Emails a code to the address of the customer.</summary>
    Task<PinCodeResult> RequestCodeAsync(Guid userId, string password, RequestOrigin origin);

    /// <summary>Returns null once the PIN is set, otherwise an error code.</summary>
    Task<string?> SetPinAsync(Guid userId, string password, string code, string pin, RequestOrigin origin);
}

/// <param name="Error">Null if a code was issued.</param>
/// <param name="RetryAfter">Set when too many codes were requested.</param>
public sealed record PinCodeResult(string? Error, TimeSpan? RetryAfter = null);
