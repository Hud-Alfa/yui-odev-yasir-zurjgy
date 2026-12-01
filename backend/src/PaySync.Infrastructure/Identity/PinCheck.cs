using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PaySync.Application.Auditing;
using PaySync.Application.Common;
using PaySync.Domain.Common;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

// PIN yalnızca burada kontrol edilir.
internal sealed partial class PinCheck(
    PaySyncDbContext db,
    PinHasher pins,
    IOptions<LimitOptions> limits,
    TimeProvider time,
    ILogger<PinCheck> logger)
{
    // PIN'i transaction bitene kadar kilitli tutar; paralel tahminler sınırı aşamaz. Token almaz: bağlantıyı
    // kesen istemci sayılmış denemeyi geri alamaz. Context PIN'i henüz izlememeli.
    // Doğru PIN sayacı sıfırlar; kaydetmek ve commit etmek çağıranın işi. Yanlış PIN burada commitRejection ile
    // commit edilir, çağıran onu kaybedemez; çağıran önce hiçbir şey değiştirmemiş olmalı. Bu commit başarısız olursa
    // deneme yine de sayılmış olabilir, bu yüzden hiçbir şey yeniden denememeli. Hata kodu döner, PIN doğruysa null.
    // authorizedAt verilirse o andan sonra kurulan PIN reddedilir; changed_at gibi veritabanı saatinden gelmeli.
    public async Task<(string? Error, int? RemainingAttempts)> CheckAsync(
        Func<Task> commitRejection,
        Guid userId,
        string pin,
        RequestOrigin origin,
        DateTimeOffset? authorizedAt = null)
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

        if (credential.ChangedAt >= authorizedAt)
        {
            return (ErrorCodes.AuthorizationExpired, null);
        }

        // CHECK kısıtı saklı PIN'in key ID'si olmasını garanti eder.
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
        await commitRejection();
        return remainingAttempts > 0
            ? (ErrorCodes.PinIncorrect, remainingAttempts)
            : (ErrorCodes.PinLocked, null);

        void AddAudit(string action, object? details = null) =>
            db.AuditLogs.Add(AuditLog.Create(action, now, origin, userId, (nameof(User), userId), details));
    }

    [LoggerMessage(LogLevel.Error, "The PIN key {KeyId} is not configured.")]
    private static partial void LogKeyMissing(ILogger logger, string keyId);
}
