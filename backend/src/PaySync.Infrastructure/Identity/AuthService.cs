using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySync.Application.Auditing;
using PaySync.Application.Auth;
using PaySync.Application.Common;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

internal sealed class AuthService(
    PaySyncDbContext db,
    UserManager<User> users,
    IPasswordHasher<User> hasher,
    PasswordCheck passwords,
    IOptions<LimitOptions> limits,
    TimeProvider time) : IAuthService
{
    public async Task<LoginResult> LoginAsync(
        string email, string password, TimeSpan lifetime, RequestOrigin origin)
    {
        var normalizedEmail = users.NormalizeEmail(email);
        var candidate = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail);
        if (candidate is null)
        {
            // Costs about as much as checking a real password, so the time says less about the email.
            hasher.HashPassword(null!, password);
            db.AuditLogs.Add(AuditLog.Create(AuditActions.LoginFailed, time.GetDatabaseNow(), origin));
            await db.SaveChangesAsync();
            return new LoginResult(null, ErrorCodes.InvalidCredentials);
        }

        var matches = passwords.Matches(candidate, password);
        return await passwords.RunAsync(ct => LoginAsync(candidate, matches, lifetime, origin, ct));
    }

    public async Task LogoutAsync(Guid sessionId, Guid userId, RequestOrigin origin, CancellationToken ct)
    {
        var now = time.GetDatabaseNow();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var closed = await db.Sessions
            .Where(s => s.Id == sessionId && s.UserId == userId && s.RevokedAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.RevokedAt, now).SetProperty(x => x.RevocationReason, Session.LogoutReason),
                ct);
        if (closed == 0)
        {
            // Another request closed it after this one was authenticated, and wrote the audit record.
            return;
        }

        db.AuditLogs.Add(AuditLog.Create(AuditActions.LoggedOut, now, origin, userId, (nameof(Session), sessionId)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public Task<CurrentUser?> FindCurrentUserAsync(Guid sessionId, Guid userId, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return (
            from session in db.Sessions
            join user in db.Users on session.UserId equals user.Id
            join customer in db.Customers on user.CustomerId equals customer.Id into customers
            from customer in customers.DefaultIfEmpty()
            where session.Id == sessionId
                && session.UserId == userId
                && session.RevokedAt == null
                && session.ExpiresAt > now
                && (user.Role == UserRole.Admin
                    || customer.Status == CustomerStatus.Active
                    || customer.Status == CustomerStatus.Suspended)
            select new CurrentUser(session.Id, user.Id, user.Role, user.CustomerId))
            .SingleOrDefaultAsync(ct);
    }

    public async Task<UserProfile> GetProfileAsync(Guid userId, CancellationToken ct)
    {
        var row = await (
            from user in db.Users
            join customer in db.Customers on user.CustomerId equals customer.Id into customers
            from customer in customers.DefaultIfEmpty()
            join pin in db.PinCredentials on user.Id equals pin.UserId into pins
            from pin in pins.DefaultIfEmpty()
            where user.Id == userId
            select new
            {
                user.Email,
                user.Role,
                user.CustomerId,
                Status = (CustomerStatus?)customer.Status,
                customer.TransactionLimit,
                HasPin = pin.PinHash != null,
                IsPinLocked = pin.LockedAt != null,
            }).SingleAsync(ct);
        PinStatus? pinStatus = row switch
        {
            { Role: UserRole.Admin } => null,
            { IsPinLocked: true } => PinStatus.Locked,
            { HasPin: true } => PinStatus.Set,
            _ => PinStatus.NotSet,
        };
        return new UserProfile(
            userId,
            row.Email!,
            row.Role,
            row.CustomerId,
            row.Status,
            pinStatus,
            row.CustomerId is null
                ? null
                : new TransactionLimits(row.TransactionLimit, limits.Value.SystemMaxTransactionLimit));
    }

    private async Task<LoginResult> LoginAsync(
        User candidate, bool matches, TimeSpan lifetime, RequestOrigin origin, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (result, user) = await passwords.CountAsync(
            candidate, matches, AuditActions.LoginFailed, origin, actorUserId: null, ct);
        var now = time.GetDatabaseNow();
        NewSession? session = null;
        string? error;

        if (result != PasswordCheck.Result.Accepted)
        {
            error = ErrorCodes.InvalidCredentials;
        }
        else if ((error = await FindCustomerErrorAsync(user, ct)) is not null)
        {
            db.AuditLogs.Add(AuditLog.Create(
                AuditActions.LoginFailed, now, origin, entity: (nameof(User), user.Id), details: new { result = error }));
        }
        else
        {
            session = new NewSession(Guid.CreateVersion7(), user.Id, (now + lifetime).TruncateToSeconds());
            db.Sessions.Add(new Session
            {
                Id = session.SessionId,
                UserId = user.Id,
                CreatedAt = now,
                ExpiresAt = session.ExpiresAt,
            });
            db.AuditLogs.Add(AuditLog.Create(
                AuditActions.LoginSucceeded, now, origin, user.Id, (nameof(Session), session.SessionId)));
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(CancellationToken.None);
        return new LoginResult(session, error);
    }

    // For use after the right password only: it reveals the state of the customer.
    private async Task<string?> FindCustomerErrorAsync(User user, CancellationToken ct)
    {
        if (user.Role == UserRole.Admin)
        {
            return null;
        }

        if (!user.EmailConfirmed)
        {
            return ErrorCodes.EmailNotVerified;
        }

        return await db.Customers.Where(c => c.Id == user.CustomerId).Select(c => c.Status).SingleAsync(ct) switch
        {
            CustomerStatus.Active or CustomerStatus.Suspended => null,
            CustomerStatus.PendingApproval => ErrorCodes.CustomerPendingApproval,
            _ => ErrorCodes.CustomerRejected,
        };
    }
}
