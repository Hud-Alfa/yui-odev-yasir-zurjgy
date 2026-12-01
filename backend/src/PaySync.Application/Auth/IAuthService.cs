using PaySync.Application.Auditing;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;

namespace PaySync.Application.Auth;

public interface IAuthService
{
    /// <summary>
    /// Opens a session. An unknown email, a wrong password and a locked account get the same
    /// error; only the right password reveals the state of the customer. It takes no token, so
    /// a client cannot keep a wrong password from being counted by disconnecting.
    /// </summary>
    Task<LoginResult> LoginAsync(string email, string password, TimeSpan lifetime, RequestOrigin origin);

    /// <summary>Closes only the given session.</summary>
    Task LogoutAsync(Guid sessionId, Guid userId, RequestOrigin origin, CancellationToken ct);

    /// <summary>
    /// Returns the caller as the database knows them now, or null if the session is not valid
    /// for this user or the customer may not use the API.
    /// </summary>
    Task<CurrentUser?> FindCurrentUserAsync(Guid sessionId, Guid userId, CancellationToken ct);

    Task<UserProfile> GetProfileAsync(Guid userId, CancellationToken ct);
}

/// <summary>Either a session or the code of the error.</summary>
public sealed record LoginResult(NewSession? Session, string? Error);

/// <param name="ExpiresAt">Whole seconds, like the expiry of a JWT.</param>
public sealed record NewSession(Guid SessionId, Guid UserId, DateTimeOffset ExpiresAt);

public sealed record CurrentUser(Guid SessionId, Guid UserId, UserRole Role, Guid? CustomerId);

/// <summary>Everything after the role is null for admins.</summary>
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
