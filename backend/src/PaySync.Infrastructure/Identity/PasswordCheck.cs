using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaySync.Application.Auditing;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

internal sealed class PasswordCheck(
    PaySyncDbContext db, UserManager<User> users, IPasswordHasher<User> hasher, TimeProvider time)
{
    // Npgsql'in komut başına varsayılan 30 saniyesinin yarısı; kilit beklemesi burada biter.
    // Başka bir deneme kilidi normalde milisaniye tutar.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    public enum Result
    {
        Accepted,
        Wrong,
        LockedOut,
    }

    // Yavaş; kilitlerden önce çalışmalı.
    public bool Matches(User candidate, string password) =>
        hasher.VerifyHashedPassword(candidate, candidate.PasswordHash!, password) != PasswordVerificationResult.Failed;

    // Denemeyi yalnızca zamana bağlı token'la çalıştırır: bağlantıyı kesen istemci sayılmış denemeyi geri alamaz.
    // Identity güncellemeleri ve commit token almaz, Npgsql zaman aşımlarıyla biter.
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> transaction)
    {
        using var limit = new CancellationTokenSource(Limit, time);
        try
        {
            return await transaction(limit.Token);
        }
        catch (OperationCanceledException e) when (limit.IsCancellationRequested)
        {
            // Npgsql kendi zaman aşımlarını böyle bildirir; Api ikisine de aynı davranır.
            throw new NpgsqlException("The attempt took too long.", new TimeoutException(null, e));
        }
    }

    // Kullanıcıyı kilitler ve denemeyi sayar. RunAsync içinde çağırın; sonuç ne olursa olsun kaydedip commit edin.
    // candidate: parolası karşılaştırılan, izlenmeyen kullanıcı.
    public async Task<(Result Result, User User)> CountAsync(
        User candidate,
        bool matches,
        string rejectedAction,
        RequestOrigin origin,
        Guid? actorUserId,
        CancellationToken ct)
    {
        var user = await db.LockUserAsync(candidate.Id, ct);
        var now = time.GetDatabaseNow();
        if (await users.IsLockedOutAsync(user))
        {
            AddAudit(rejectedAction, new { result = "LOCKED_OUT" });
            return (Result.LockedOut, user);
        }

        // Parola, istek kilidi beklerken değişmiş olabilir.
        if (matches && user.PasswordHash == candidate.PasswordHash && user.SecurityStamp == candidate.SecurityStamp)
        {
            EnsureSucceeded(await users.ResetAccessFailedCountAsync(user));
            return (Result.Accepted, user);
        }

        AddAudit(rejectedAction);
        EnsureSucceeded(await users.AccessFailedAsync(user));
        if (!await users.IsLockedOutAsync(user))
        {
            return (Result.Wrong, user);
        }

        AddAudit(AuditActions.UserLockedOut);
        return (Result.LockedOut, user);

        void AddAudit(string action, object? details = null) =>
            db.AuditLogs.Add(AuditLog.Create(action, now, origin, actorUserId, (nameof(User), user.Id), details));
    }

    // Başarısız güncelleme, sayılmış deneme sanılmamalı.
    private static void EnsureSucceeded(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(
                $"Identity rejected the update: {string.Join(", ", result.Errors.Select(e => e.Code))}.");
        }
    }
}

internal static class UserLock
{
    /// <summary>Context kullanıcıyı henüz izlememeli, yoksa eski değerleri döndürür.</summary>
    public static async Task<User> LockUserAsync(this PaySyncDbContext db, Guid id, CancellationToken ct) =>
        (await db.Users.FromSql($"SELECT * FROM users WHERE id = {id} FOR NO KEY UPDATE").ToListAsync(ct)).Single();
}
