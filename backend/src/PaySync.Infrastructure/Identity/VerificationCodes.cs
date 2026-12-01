using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaySync.Application.Auditing;
using PaySync.Domain.Common;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

/// <summary>
/// Issues and checks emailed codes inside the transaction of the caller. Every limit is read
/// from the database and uses its clock.
/// </summary>
internal sealed partial class VerificationCodes(
    PaySyncDbContext db, IOptions<CodeKeys> keys, ILogger<VerificationCodes> logger)
{
    private const int MaxFailedAttempts = 5;
    private const int MaxPerHour = 5;
    private const int MaxPinSetupPerDay = 10;

    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(60);

    public enum CheckResult
    {
        Accepted,
        Invalid,
        KeyMissing,
    }

    /// <summary>
    /// Replaces the current code, or returns no code and how long to wait. The caller must hold
    /// the lock on the user, and may email the code only after the commit.
    /// </summary>
    public async Task<(string? Code, DateTimeOffset ExpiresAt, TimeSpan RetryAfter)> IssueAsync(
        Guid userId, VerificationPurpose purpose, RequestOrigin origin, Guid? actorUserId, CancellationToken ct)
    {
        var now = await db.GetDatabaseClockAsync(ct);
        // Every code counts, whatever its state. Newest first.
        var issued = await db.VerificationCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose)
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => c.CreatedAt)
            .Take(MaxPinSetupPerDay)
            .ToListAsync(ct);
        TimeSpan[] waits =
        [
            WaitFor(1, MinInterval),
            WaitFor(MaxPerHour, Hour),
            purpose == VerificationPurpose.PinSetup ? WaitFor(MaxPinSetupPerDay, Day) : TimeSpan.Zero,
        ];
        var retryAfter = waits.Max();
        if (retryAfter > TimeSpan.Zero)
        {
            return (null, default, retryAfter);
        }

        // Before the insert: a unique index allows one current code per user and purpose.
        await db.VerificationCodes
            .Where(c => c.UserId == userId && c.Purpose == purpose && c.ConsumedAt == null && c.InvalidatedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.InvalidatedAt, now), ct);

        var id = Guid.CreateVersion7();
        var expiresAt = now + Lifetime;
        var keyId = keys.Value.ActiveId;
        var code = RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);
        db.VerificationCodes.Add(new VerificationCode
        {
            Id = id,
            UserId = userId,
            Purpose = purpose,
            CodeHash = ComputeHash(keys.Value.Find(keyId)!, keyId, id, userId, purpose, code),
            CodeKeyId = keyId,
            CreatedAt = now,
            ExpiresAt = expiresAt,
        });
        AddAudit(AuditActions.VerificationCodeIssued, now, origin, actorUserId, id, new { purpose = purpose.ToString() });
        await db.SaveChangesAsync(ct);
        return (code, expiresAt, TimeSpan.Zero);

        // A window has room again once its max-th newest code has left it.
        TimeSpan WaitFor(int max, TimeSpan window) =>
            issued.Count < max ? TimeSpan.Zero : issued[max - 1] + window - now;
    }

    /// <summary>
    /// Locks the current code and checks it. To use up the code or count the failed attempt,
    /// the caller has to save and commit.
    /// </summary>
    public async Task<CheckResult> CheckAsync(
        Guid userId, VerificationPurpose purpose, string code, RequestOrigin origin, Guid? actorUserId)
    {
        // After waiting for the lock PostgreSQL checks the conditions again, so a code that was
        // used in the meantime is not found.
        var current = (await db.VerificationCodes
            .FromSql(
                $"""
                SELECT * FROM verification_codes
                WHERE user_id = {userId} AND purpose = {purpose.ToString()}
                    AND consumed_at IS NULL AND invalidated_at IS NULL
                FOR NO KEY UPDATE
                """)
            .ToListAsync()).SingleOrDefault();
        var now = await db.GetDatabaseClockAsync(CancellationToken.None);
        if (current is null || current.ExpiresAt <= now)
        {
            return CheckResult.Invalid;
        }

        if (keys.Value.Find(current.CodeKeyId) is not { } key)
        {
            LogKeyMissing(logger, current.CodeKeyId);
            return CheckResult.KeyMissing;
        }

        var hash = ComputeHash(key, current.CodeKeyId, current.Id, userId, purpose, code);
        if (CryptographicOperations.FixedTimeEquals(hash, current.CodeHash))
        {
            current.ConsumedAt = now;
            return CheckResult.Accepted;
        }

        current.FailedAttempts++;
        if (current.FailedAttempts >= MaxFailedAttempts)
        {
            current.InvalidatedAt = now;
        }

        AddAudit(
            AuditActions.VerificationCodeRejected, now, origin, actorUserId, current.Id,
            new { purpose = purpose.ToString(), failedAttempts = current.FailedAttempts });
        return CheckResult.Invalid;
    }

    private static byte[] ComputeHash(
        byte[] key, string keyId, Guid id, Guid userId, VerificationPurpose purpose, string code) =>
        HMACSHA256.HashData(key, CanonicalEncoding.Encode(
            "code-v1", keyId, CanonicalEncoding.Format(id), CanonicalEncoding.Format(userId), purpose.ToString(), code));

    private void AddAudit(
        string action, DateTimeOffset now, RequestOrigin origin, Guid? actorUserId, Guid codeId, object details) =>
        db.AuditLogs.Add(AuditLog.Create(
            action, now, origin, actorUserId, (nameof(VerificationCode), codeId), details));

    [LoggerMessage(LogLevel.Error, "The verification code key {KeyId} is not configured.")]
    private static partial void LogKeyMissing(ILogger logger, string keyId);
}
