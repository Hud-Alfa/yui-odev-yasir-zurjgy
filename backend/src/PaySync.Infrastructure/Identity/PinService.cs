using Microsoft.EntityFrameworkCore;
using PaySync.Application.Auditing;
using PaySync.Application.Auth;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Email;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

internal sealed class PinService(
    PaySyncDbContext db,
    PasswordCheck passwords,
    VerificationCodes codes,
    PinHasher pins,
    CodeEmailSender emails) : IPinService
{
    public async Task<PinCodeResult> RequestCodeAsync(Guid userId, string password, RequestOrigin origin)
    {
        var candidate = await FindUserAsync(userId);
        if (await CheckPasswordAsync(candidate, password, origin) is { } error)
        {
            return new PinCodeResult(error);
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = await db.LockUserAsync(userId, CancellationToken.None);
        // Kilitlenmez: PIN kurulurken durum yeniden kontrol edilir.
        if (!await db.Customers.AnyAsync(c => c.Id == user.CustomerId && c.Status == CustomerStatus.Active))
        {
            return new PinCodeResult(ErrorCodes.CustomerNotActive);
        }

        var (code, expiresAt, retryAfter) = await codes.IssueAsync(
            userId, VerificationPurpose.PinSetup, origin, actorUserId: userId, CancellationToken.None);
        if (code is null)
        {
            return new PinCodeResult(ErrorCodes.RateLimited, retryAfter);
        }

        await transaction.CommitAsync();
        emails.Enqueue(user.Email!, VerificationPurpose.PinSetup, code, expiresAt);
        return new PinCodeResult(null);
    }

    public async Task<string?> SetPinAsync(
        Guid userId, string password, string code, string pin, RequestOrigin origin)
    {
        var user = await FindUserAsync(userId);
        if (await CheckPasswordAsync(user, password, origin) is { } error)
        {
            return error;
        }

        // Yavaş; kilitlerden önce çalışmalı.
        var (hash, keyId) = pins.Hash(userId, pin);

        // Kilit sırası: kod, PIN, müşteri.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var check = await codes.CheckAsync(
            userId, VerificationPurpose.PinSetup, code, origin, actorUserId: userId);
        var credential = (await db.PinCredentials
            .FromSql($"SELECT * FROM pin_credentials WHERE user_id = {userId} FOR NO KEY UPDATE")
            .ToListAsync()).Single();
        // Paylaşımlı kilit; bu transaction bitene kadar müşteri askıya alınamaz.
        var status = (await db.Database
            .SqlQuery<string>($"SELECT status AS \"Value\" FROM customers WHERE id = {user.CustomerId} FOR SHARE")
            .ToListAsync()).Single();
        if (status != nameof(CustomerStatus.Active))
        {
            return ErrorCodes.CustomerNotActive;
        }

        if (check == VerificationCodes.CheckResult.KeyMissing)
        {
            return ErrorCodes.TemporarilyUnavailable;
        }

        if (check == VerificationCodes.CheckResult.Accepted)
        {
            var now = await db.GetDatabaseClockAsync(CancellationToken.None);
            credential.PinHash = hash;
            credential.PinKeyId = keyId;
            credential.ChangedAt = now;
            credential.FailedAttempts = 0;
            credential.LockedAt = null;
            db.AuditLogs.Add(AuditLog.Create(AuditActions.PinSet, now, origin, userId, (nameof(User), userId)));
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return check == VerificationCodes.CheckResult.Accepted ? null : ErrorCodes.VerificationCodeInvalid;
    }

    private Task<User> FindUserAsync(Guid userId) => db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);

    // Kendi başına commit eder; sonra ne olursa olsun yanlış parola sayılmış kalır.
    private async Task<string?> CheckPasswordAsync(User candidate, string password, RequestOrigin origin)
    {
        var matches = passwords.Matches(candidate, password);
        var result = await passwords.RunAsync(async ct =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var (counted, _) = await passwords.CountAsync(
                candidate, matches, AuditActions.PasswordRejected, origin, actorUserId: candidate.Id, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(CancellationToken.None);
            return counted;
        });
        // Sonraki transaction satırları yeniden okumalı.
        db.ChangeTracker.Clear();
        return result switch
        {
            PasswordCheck.Result.Accepted => null,
            PasswordCheck.Result.Wrong => ErrorCodes.PasswordIncorrect,
            _ => ErrorCodes.PasswordLocked,
        };
    }
}
