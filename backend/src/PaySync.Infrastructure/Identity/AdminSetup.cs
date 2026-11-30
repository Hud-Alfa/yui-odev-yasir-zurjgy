using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using PaySync.Application.Auditing;
using PaySync.Application.Auth;
using PaySync.Domain.Users;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

internal sealed class AdminSetup(PaySyncDbContext db, UserManager<User> users, TimeProvider time) : IAdminSetup
{
    public async Task<IReadOnlyList<string>> CreateFirstAdminAsync(string email, string password, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.Users.AnyAsync(u => u.Role == UserRole.Admin, ct))
        {
            return ["AdminAlreadyExists"];
        }

        var admin = new User
        {
            Id = Guid.CreateVersion7(),
            Role = UserRole.Admin,
            UserName = email,
            Email = email,
            // The operator vouches for this address; no code is sent to it.
            EmailConfirmed = true,
        };
        var result = await users.CreateAsync(admin, password);
        if (!result.Succeeded)
        {
            return [.. result.Errors.Select(e => e.Code)];
        }

        var origin = new RequestOrigin(ActivityTraceId.CreateRandom().ToHexString(), ClientIp: null);
        db.AuditLogs.Add(AuditLog.Create(
            AuditActions.AdminCreated, time.GetDatabaseNow(), origin, entity: (nameof(User), admin.Id)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return [];
    }
}
