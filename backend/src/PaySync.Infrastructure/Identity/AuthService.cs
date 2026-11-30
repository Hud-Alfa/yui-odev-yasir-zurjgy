using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PaySync.Application.Auditing;
using PaySync.Application.Auth;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

internal sealed class AuthService(
    PaySyncDbContext db,
    UserManager<User> users,
    IPasswordHasher<User> hasher,
    TimeProvider time) : IAuthService
{
    public async Task<NewSession?> LoginAsync(
        string email, string password, TimeSpan lifetime, RequestOrigin origin, CancellationToken ct)
    {
        // Only admins can sign in so far. Customers need the email and approval checks first.
        var normalizedEmail = users.NormalizeEmail(email);
        var candidate = await db.Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail && u.Role == UserRole.Admin, ct);

        if (candidate is null)
        {
            // Costs about as much as checking a real password, so the time says less about the email.
            hasher.HashPassword(null!, password);
            db.AuditLogs.Add(AuditLog.Create(AuditActions.LoginFailed, time.GetDatabaseNow(), origin));
            await db.SaveChangesAsync(ct);
            return null;
        }

        // Checked before the lock, because it is slow.
        var verified = hasher.VerifyHashedPassword(candidate, candidate.PasswordHash!, password)
            != PasswordVerificationResult.Failed;

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = (await db.Users
            .FromSql($"SELECT * FROM users WHERE id = {candidate.Id} FOR NO KEY UPDATE")
            .ToListAsync(ct)).Single();
        var now = time.GetDatabaseNow();
        NewSession? session = null;

        if (await users.IsLockedOutAsync(user))
        {
            db.AuditLogs.Add(AuditLog.Create(
                AuditActions.LoginFailed, now, origin, entity: (nameof(User), user.Id), details: new { result = "LOCKED_OUT" }));
        }
        // The password may have changed while this request waited for the lock.
        else if (!verified || user.PasswordHash != candidate.PasswordHash || user.SecurityStamp != candidate.SecurityStamp)
        {
            db.AuditLogs.Add(AuditLog.Create(AuditActions.LoginFailed, now, origin, entity: (nameof(User), user.Id)));
            EnsureSucceeded(await users.AccessFailedAsync(user));
            if (await users.IsLockedOutAsync(user))
            {
                db.AuditLogs.Add(AuditLog.Create(AuditActions.UserLockedOut, now, origin, entity: (nameof(User), user.Id)));
            }
        }
        else
        {
            EnsureSucceeded(await users.ResetAccessFailedCountAsync(user));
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
        await transaction.CommitAsync(ct);
        return session;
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

    // A failed update must not be taken for a counted attempt.
    private static void EnsureSucceeded(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Identity rejected the update: {string.Join(", ", result.Errors.Select(e => e.Code))}.");
        }
    }
}
