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

// Çağıranın transaction'ı içinde e-posta kodlarını verir ve kontrol eder.
// Her limit veritabanından okunur ve onun saatini kullanır.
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

    // Mevcut kodu değiştirir ya da kod vermeyip ne kadar beklenmesi gerektiğini döner. Çağıran kullanıcı
    // kilidini tutmalı; kodu ancak commit'ten sonra e-postalayabilir.
    public async Task<(string? Code, DateTimeOffset ExpiresAt, TimeSpan RetryAfter)> IssueAsync(
        Guid userId, VerificationPurpose purpose, RequestOrigin origin, Guid? actorUserId, CancellationToken ct)
    {
        var now = await db.GetDatabaseClockAsync(ct);
        // Durumu ne olursa olsun her kod sayılır.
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

        // Insert'ten önce: benzersiz indeks kullanıcı ve amaç başına tek geçerli koda izin verir.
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

        TimeSpan WaitFor(int max, TimeSpan window) =>
            issued.Count < max ? TimeSpan.Zero : issued[max - 1] + window - now;
    }

    // Geçerli kodu kilitler ve kontrol eder. Kodu tüketmek veya yanlış denemeyi saymak için
    // çağıranın kaydedip commit etmesi gerekir.
    public async Task<CheckResult> CheckAsync(
        Guid userId, VerificationPurpose purpose, string code, RequestOrigin origin, Guid? actorUserId)
    {
        // Kilidi bekledikten sonra PostgreSQL koşulları yeniden kontrol eder; bu arada kullanılan kod bulunmaz.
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
