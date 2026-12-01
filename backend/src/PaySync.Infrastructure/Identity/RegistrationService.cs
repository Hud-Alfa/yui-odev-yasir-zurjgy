using System.Globalization;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using PaySync.Application.Auditing;
using PaySync.Application.Auth;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Domain.Users;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Email;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Identity;

internal sealed class RegistrationService(
    PaySyncDbContext db,
    UserManager<User> users,
    VerificationCodes codes,
    CodeEmailSender emails,
    TimeProvider time) : IRegistrationService
{
    public async Task<RegistrationResult> RegisterAsync(
        Registration registration, RequestOrigin origin, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = time.GetDatabaseNow();
        var customer = new Customer
        {
            Id = Guid.CreateVersion7(),
            CustomerNumber = await CreateCustomerNumberAsync(ct),
            FirstName = registration.FirstName.Trim(),
            LastName = registration.LastName.Trim(),
            Phone = registration.Phone,
            Status = CustomerStatus.PendingApproval,
            CreatedAt = now,
            UpdatedAt = now,
        };
        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Role = UserRole.Customer,
            CustomerId = customer.Id,
            UserName = registration.Email,
            Email = registration.Email,
        };

        db.Customers.Add(customer);
        IdentityResult created;
        try
        {
            created = await users.CreateAsync(user, registration.Password);
        }
        // Identity aradıktan sonra başka bir istek aynı e-postayı kaydetti.
        catch (DbUpdateException e) when (e.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "uq_users_normalized_email" or "uq_users_normalized_user_name",
        })
        {
            return new RegistrationResult(null, []);
        }

        if (!created.Succeeded)
        {
            // Identity önce parolayı kontrol eder. İstek zaten doğrulandı; kullanıcıda yanlış olabilecek
            // tek şey alınmış e-postadır.
            return new RegistrationResult(
                null, [.. created.Errors.Select(e => e.Code).Where(c => c.StartsWith("Password", StringComparison.Ordinal))]);
        }

        // PIN endpoint'leri bu satırı kilitler; ilk PIN'den önce var olmalı.
        db.PinCredentials.Add(new PinCredential { UserId = user.Id });
        db.AuditLogs.Add(AuditLog.Create(
            AuditActions.CustomerRegistered, now, origin, entity: (nameof(Customer), customer.Id)));
        var (code, expiresAt, _) = await codes.IssueAsync(
            user.Id, VerificationPurpose.EmailVerification, origin, actorUserId: null, ct);
        await transaction.CommitAsync(ct);

        emails.Enqueue(registration.Email, VerificationPurpose.EmailVerification, code!, expiresAt);
        return new RegistrationResult(customer, []);
    }

    public async Task<string?> VerifyEmailAsync(string email, string code, RequestOrigin origin)
    {
        if (await FindUserIdAsync(email, CancellationToken.None) is not { } userId)
        {
            return ErrorCodes.VerificationCodeInvalid;
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        var user = await db.LockUserAsync(userId, CancellationToken.None);
        var check = await codes.CheckAsync(
            user.Id, VerificationPurpose.EmailVerification, code, origin, actorUserId: null);
        if (check == VerificationCodes.CheckResult.KeyMissing)
        {
            return ErrorCodes.TemporarilyUnavailable;
        }

        if (check == VerificationCodes.CheckResult.Accepted)
        {
            user.EmailConfirmed = true;
            db.AuditLogs.Add(AuditLog.Create(
                AuditActions.EmailVerified, time.GetDatabaseNow(), origin, entity: (nameof(User), user.Id)));
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return check == VerificationCodes.CheckResult.Accepted ? null : ErrorCodes.VerificationCodeInvalid;
    }

    public async Task ResendEmailCodeAsync(string email, RequestOrigin origin, CancellationToken ct)
    {
        if (await FindUserIdAsync(email, ct) is not { } userId)
        {
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var user = await db.LockUserAsync(userId, ct);
        if (user.EmailConfirmed)
        {
            return;
        }

        var (code, expiresAt, _) = await codes.IssueAsync(
            user.Id, VerificationPurpose.EmailVerification, origin, actorUserId: null, ct);
        if (code is null)
        {
            return;
        }

        await transaction.CommitAsync(ct);
        emails.Enqueue(user.Email!, VerificationPurpose.EmailVerification, code, expiresAt);
    }

    private Task<Guid?> FindUserIdAsync(string email, CancellationToken ct)
    {
        var normalizedEmail = users.NormalizeEmail(email);
        return db.Users
            .Where(u => u.NormalizedEmail == normalizedEmail && u.Role == UserRole.Customer)
            .Select(u => (Guid?)u.Id)
            .SingleOrDefaultAsync(ct);
    }

    // shortcut: 9 milyarlık aralıktan aynı numarayı commit'ten önce çeken iki kayıttan biri 500 alır.
    // Risk saklı müşteri sayısıyla değil, aynı anda çalışan kayıtlarla büyür. Binlercesi aynı anda
    // çalışırsa insert yeniden denenmeli.
    private async Task<string> CreateCustomerNumberAsync(CancellationToken ct)
    {
        string number;
        do
        {
            number = RandomNumberGenerator.GetInt32(1, 10).ToString(CultureInfo.InvariantCulture)
                + RandomNumberGenerator.GetInt32(1_000_000_000).ToString("D9", CultureInfo.InvariantCulture);
        }
        while (await db.Customers.AnyAsync(c => c.CustomerNumber == number, ct));

        return number;
    }
}
