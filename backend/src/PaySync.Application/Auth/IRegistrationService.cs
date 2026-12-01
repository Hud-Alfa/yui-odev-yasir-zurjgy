using PaySync.Application.Auditing;
using PaySync.Domain.Customers;

namespace PaySync.Application.Auth;

/// <summary>Customer registration and the email code that completes it.</summary>
public interface IRegistrationService
{
    /// <summary>Creates a customer who waits for approval, and emails the verification code.</summary>
    Task<RegistrationResult> RegisterAsync(Registration registration, RequestOrigin origin, CancellationToken ct);

    /// <summary>
    /// Returns null once the email is verified, otherwise an error code. Every problem with the
    /// email or the code gives the same error code. Like login, it takes no token.
    /// </summary>
    Task<string?> VerifyEmailAsync(string email, string code, RequestOrigin origin);

    /// <summary>Emails a new code if one may be sent. The caller cannot tell whether it was.</summary>
    Task ResendEmailCodeAsync(string email, RequestOrigin origin, CancellationToken ct);
}

public sealed record Registration(string Email, string Password, string FirstName, string LastName, string? Phone);

/// <param name="Customer">Null if the email is taken or the password is not accepted.</param>
/// <param name="PasswordErrors">Which password rules were broken. Empty if the email is taken.</param>
public sealed record RegistrationResult(Customer? Customer, IReadOnlyList<string> PasswordErrors);
