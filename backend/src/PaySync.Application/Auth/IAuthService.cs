using PaySync.Application.Auditing;
using PaySync.Domain.Users;

namespace PaySync.Application.Auth;

public interface IAuthService
{
    /// <summary>
    /// Opens a session, or returns null. Null never says why: an unknown email, a wrong
    /// password and a locked account look the same.
    /// </summary>
    Task<NewSession?> LoginAsync(
        string email, string password, TimeSpan lifetime, RequestOrigin origin, CancellationToken ct);

    /// <summary>Closes only the given session.</summary>
    Task LogoutAsync(Guid sessionId, Guid userId, RequestOrigin origin, CancellationToken ct);

    /// <summary>
    /// Returns the caller as the database knows them now, or null if the session is not valid
    /// for this user or the customer may not use the API.
    /// </summary>
    Task<CurrentUser?> FindCurrentUserAsync(Guid sessionId, Guid userId, CancellationToken ct);
}

/// <param name="ExpiresAt">Whole seconds, like the expiry of a JWT.</param>
public sealed record NewSession(Guid SessionId, Guid UserId, DateTimeOffset ExpiresAt);

public sealed record CurrentUser(Guid SessionId, Guid UserId, UserRole Role, Guid? CustomerId);
