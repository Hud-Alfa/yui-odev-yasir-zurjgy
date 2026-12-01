using PaySync.Application.Auditing;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;

namespace PaySync.Application.Auth;

public interface IAuthService
{
    // Bilinmeyen e-posta, yanlış parola ve kilitli hesap aynı hatayı alır; yalnızca doğru parola
    // müşterinin durumunu açığa çıkarır. Token almaz: istemci bağlantıyı keserek sayımı engelleyemez.
    Task<LoginResult> LoginAsync(string email, string password, TimeSpan lifetime, RequestOrigin origin);

    Task LogoutAsync(Guid sessionId, Guid userId, RequestOrigin origin, CancellationToken ct);

    // Çağıranı veritabanının şimdiki haliyle döndürür; oturum bu kullanıcı için geçerli değilse
    // veya müşteri API'yi kullanamıyorsa null.
    Task<CurrentUser?> FindCurrentUserAsync(Guid sessionId, Guid userId, CancellationToken ct);

    Task<UserProfile> GetProfileAsync(Guid userId, CancellationToken ct);
}

public sealed record LoginResult(NewSession? Session, string? Error);

public sealed record NewSession(Guid SessionId, Guid UserId, DateTimeOffset ExpiresAt);

public sealed record CurrentUser(Guid SessionId, Guid UserId, UserRole Role, Guid? CustomerId);

public sealed record UserProfile(
    Guid UserId,
    string Email,
    UserRole Role,
    Guid? CustomerId,
    CustomerStatus? CustomerStatus,
    PinStatus? PinStatus,
    TransactionLimits? Limits);

public enum PinStatus
{
    NotSet,
    Set,
    Locked,
}
