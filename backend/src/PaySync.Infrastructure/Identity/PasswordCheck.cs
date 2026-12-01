using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaySync.Application.Auditing;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

/// <summary>The part of a password check that login and the PIN endpoints share.</summary>
internal sealed class PasswordCheck(
    PaySyncDbContext db, UserManager<User> users, IPasswordHasher<User> hasher, TimeProvider time)
{
    // Half the 30 seconds that Npgsql gives each command by default, so a wait for the lock
    // ends here. Another attempt normally holds it for milliseconds.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);

    public enum Result
    {
        Accepted,
        Wrong,
        LockedOut,
    }

    /// <summary>Slow, so it runs before the user is locked.</summary>
    public bool Matches(User candidate, string password) =>
        hasher.VerifyHashedPassword(candidate, candidate.PasswordHash!, password) != PasswordVerificationResult.Failed;

    /// <summary>
    /// Runs the transaction of an attempt with a token that depends on the time only: a client
    /// that disconnects must not undo a counted attempt. The updates of Identity and the commit
    /// take no token, so they end with the timeouts of Npgsql.
    /// </summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> transaction)
    {
        using var limit = new CancellationTokenSource(Limit, time);
        try
        {
            return await transaction(limit.Token);
        }
        catch (OperationCanceledException e) when (limit.IsCancellationRequested)
        {
            // Npgsql reports its own timeouts like this, so the Api treats both alike.
            throw new NpgsqlException("The attempt took too long.", new TimeoutException(null, e));
        }
    }

    /// <summary>
    /// Locks the user and counts the attempt. Call it inside <see cref="RunAsync"/>, then save
    /// and commit whatever the result is.
    /// </summary>
    /// <param name="candidate">The untracked user whose password was compared.</param>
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

        // The password may have changed while this request waited for the lock.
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

internal static class UserLock
{
    /// <summary>The context must not track the user yet, or it would return the older values.</summary>
    public static async Task<User> LockUserAsync(this PaySyncDbContext db, Guid id, CancellationToken ct) =>
        (await db.Users.FromSql($"SELECT * FROM users WHERE id = {id} FOR NO KEY UPDATE").ToListAsync(ct)).Single();
}
