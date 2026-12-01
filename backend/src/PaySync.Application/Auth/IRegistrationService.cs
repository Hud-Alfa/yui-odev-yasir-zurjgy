using PaySync.Application.Auditing;
using PaySync.Domain.Customers;

namespace PaySync.Application.Auth;

public interface IRegistrationService
{
    Task<RegistrationResult> RegisterAsync(Registration registration, RequestOrigin origin, CancellationToken ct);

    // E-posta doğrulandıysa null, değilse hata kodu. E-posta veya kodla ilgili her sorun aynı kodu
    // verir; login gibi token almaz.
    Task<string?> VerifyEmailAsync(string email, string code, RequestOrigin origin);

    /// <summary>Gönderilebiliyorsa yeni kod yollar; çağıran gönderilip gönderilmediğini anlayamaz.</summary>
    Task ResendEmailCodeAsync(string email, RequestOrigin origin, CancellationToken ct);
}

public sealed record Registration(string Email, string Password, string FirstName, string LastName, string? Phone);

public sealed record RegistrationResult(Customer? Customer, IReadOnlyList<string> PasswordErrors);
