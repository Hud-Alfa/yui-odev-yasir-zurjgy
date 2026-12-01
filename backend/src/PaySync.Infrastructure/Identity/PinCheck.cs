using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaySync.Application.Auditing;
using PaySync.Application.Common;
using PaySync.Domain.Common;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

/// <summary>The only place that checks a PIN.</summary>
internal sealed partial class PinCheck(
    PaySyncDbContext db,
    PinHasher pins,
    IOptions<LimitOptions> limits,
    TimeProvider time,
    ILogger<PinCheck> logger)
{
    /// <summary>
    /// Keeps the PIN locked until the transaction ends, so parallel guesses cannot get around
    /// the limit. It takes no token: a client that disconnects must not undo a counted attempt.
    /// The context must not track the PIN yet.
    /// <para>
    /// A right PIN resets the count, which the caller has to save and commit. A wrong PIN is
    /// committed here, so no caller can lose it. The caller must not have changed anything yet.
    /// If that commit fails, the attempt may still have been counted, so nothing may retry it.
    /// </para>
    /// </summary>
    /// <returns>The code of the error, or null if the PIN is right.</returns>
    public async Task<(string? Error, int? RemainingAttempts)> CheckAsync(
        IDbContextTransaction transaction, Guid userId, string pin, RequestOrigin origin)
    {
        var credential = (await db.PinCredentials
            .FromSql($"SELECT * FROM pin_credentials WHERE user_id = {userId} FOR NO KEY UPDATE")
            .ToListAsync()).Single();
        if (credential.PinHash is null)
        {
            return (ErrorCodes.PinNotSet, null);
        }

        if (credential.LockedAt is not null)
        {
            return (ErrorCodes.PinLocked, null);
        }

        // A check constraint makes sure that a stored PIN has a key ID.
        var matches = pins.Verify(userId, credential.PinHash, credential.PinKeyId!, pin);
        if (matches is null)
        {
            LogKeyMissing(logger, credential.PinKeyId!);
            return (ErrorCodes.TemporarilyUnavailable, null);
        }

        if (matches.Value)
        {
            credential.FailedAttempts = 0;
            return (null, null);
        }

        var now = time.GetDatabaseNow();
        credential.FailedAttempts++;
        AddAudit(AuditActions.PinRejected, new { failedAttempts = credential.FailedAttempts });
        var remainingAttempts = limits.Value.MaxPinAttempts - credential.FailedAttempts;
        if (remainingAttempts <= 0)
        {
            credential.LockedAt = now;
            AddAudit(AuditActions.PinLocked);
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return remainingAttempts > 0
            ? (ErrorCodes.PinIncorrect, remainingAttempts)
            : (ErrorCodes.PinLocked, null);

        void AddAudit(string action, object? details = null) =>
            db.AuditLogs.Add(AuditLog.Create(action, now, origin, userId, (nameof(User), userId), details));
    }

    [LoggerMessage(LogLevel.Error, "The PIN key {KeyId} is not configured.")]
    private static partial void LogKeyMissing(ILogger logger, string keyId);
}
