using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PaySync.Application.Auditing;
using PaySync.Application.Common;
using PaySync.Application.Customers;
using PaySync.Domain.Common;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Identity;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Customers;

internal sealed class CustomerService(
    PaySyncDbContext db,
    UserManager<User> users,
    PinCheck pins,
    IOptions<LimitOptions> limits,
    TimeProvider time) : ICustomerService
{
    private const string Version = "xmin";

    private static readonly Expression<Func<Row, CustomerProfile>> ToProfile = r => new CustomerProfile(
        r.Customer.Id,
        r.Customer.CustomerNumber,
        r.User.Email!,
        r.Customer.FirstName,
        r.Customer.LastName,
        r.Customer.Phone,
        r.Customer.Status,
        r.Customer.CreatedAt,
        EF.Property<uint>(r.Customer, Version));

    // Registration gives every customer exactly one user.
    private IQueryable<Row> Rows =>
        from customer in db.Customers
        join user in db.Users on customer.Id equals user.CustomerId
        select new Row { Customer = customer, User = user };

    public async Task<CustomerPage> ListAsync(CustomerFilter filter, int page, int pageSize, CancellationToken ct)
    {
        var rows = Rows;
        if (filter.CustomerNumber is { } number)
        {
            rows = rows.Where(r => r.Customer.CustomerNumber == number);
        }

        if (filter.Email is not null)
        {
            var email = users.NormalizeEmail(filter.Email);
            rows = rows.Where(r => r.User.NormalizedEmail == email);
        }

        if (filter.Name is not null)
        {
            var name = filter.Name
                .Replace(@"\", @"\\", StringComparison.Ordinal)
                .Replace("%", @"\%", StringComparison.Ordinal)
                .Replace("_", @"\_", StringComparison.Ordinal);
            rows = rows.Where(r =>
                EF.Functions.ILike(r.Customer.FirstName + " " + r.Customer.LastName, $"%{name}%", @"\"));
        }

        if (filter.Status is { } status)
        {
            rows = rows.Where(r => r.Customer.Status == status);
        }

        rows = filter.OldestFirst
            ? rows.OrderBy(r => r.Customer.CreatedAt).ThenBy(r => r.Customer.Id)
            : rows.OrderByDescending(r => r.Customer.CreatedAt).ThenByDescending(r => r.Customer.Id);
        // One more than fits, to see whether there is a next page.
        var found = await rows
            .Skip((page - 1) * pageSize).Take(pageSize + 1).Select(ToProfile).ToListAsync(ct);
        return new CustomerPage([.. found.Take(pageSize)], page, pageSize, found.Count > pageSize);
    }

    public Task<CustomerProfile?> FindAsync(Guid id, Guid? scope, CancellationToken ct) =>
        Rows.Where(r => r.Customer.Id == id && (scope == null || r.Customer.Id == scope))
            .Select(ToProfile)
            .SingleOrDefaultAsync(ct);

    public async Task<CustomerResult> UpdateAsync(
        Guid id, Guid? scope, CustomerUpdate update, Guid userId, RequestOrigin origin, CancellationToken ct)
    {
        if (scope is not null && scope != id)
        {
            return new CustomerResult(null, ErrorCodes.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.LockCustomerAsync(id, ct) is not { } customer)
        {
            return new CustomerResult(null, ErrorCodes.NotFound);
        }

        if (db.Entry(customer).Property<uint>(Version).CurrentValue != update.Version)
        {
            return new CustomerResult(null, ErrorCodes.ConcurrencyConflict);
        }

        customer.FirstName = update.FirstName.Trim();
        customer.LastName = update.LastName.Trim();
        customer.Phone = update.Phone;
        // Before UpdatedAt, which always changes. Only the names, because the values are personal data.
        var changedFields = db.Entry(customer).Properties
            .Where(p => p.IsModified)
            .Select(p => JsonNamingPolicy.CamelCase.ConvertName(p.Metadata.Name))
            .Order(StringComparer.Ordinal)
            .ToArray();
        var now = time.GetDatabaseNow();
        customer.UpdatedAt = now;
        if (changedFields.Length > 0)
        {
            db.AuditLogs.Add(AuditLog.Create(
                AuditActions.CustomerProfileUpdated, now, origin, userId, (nameof(Customer), id),
                new { changedFields }));
        }

        await db.SaveChangesAsync(ct);
        // Before the commit, so the answer cannot contain a later update.
        var profile = await FindAsync(id, scope, ct);
        await transaction.CommitAsync(ct);
        return new CustomerResult(profile, null);
    }

    public async Task<CustomerResult> ChangeStatusAsync(
        Guid id,
        CustomerStatus oldStatus,
        CustomerStatus newStatus,
        string? reason,
        Guid adminId,
        RequestOrigin origin,
        CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.LockCustomerAsync(id, ct) is not { } customer)
        {
            return new CustomerResult(null, ErrorCodes.NotFound);
        }

        if (customer.Status != oldStatus)
        {
            return new CustomerResult(null, ErrorCodes.InvalidStateTransition);
        }

        // The user is not locked: a verified email stays verified.
        if (oldStatus == CustomerStatus.PendingApproval
            && newStatus == CustomerStatus.Active
            && !await db.Users.AnyAsync(u => u.CustomerId == id && u.EmailConfirmed, ct))
        {
            return new CustomerResult(null, ErrorCodes.EmailNotVerified);
        }

        var now = time.GetDatabaseNow();
        customer.Status = newStatus;
        customer.UpdatedAt = now;
        db.AuditLogs.Add(AuditLog.Create(
            AuditActions.CustomerStatusChanged, now, origin, adminId, (nameof(Customer), id),
            new { from = oldStatus.ToString(), to = newStatus.ToString(), reason }));
        await db.SaveChangesAsync(ct);
        var profile = await FindAsync(id, scope: null, ct);
        await transaction.CommitAsync(ct);
        return new CustomerResult(profile, null);
    }

    public async Task<TransactionLimitResult> SetTransactionLimitAsync(
        Guid customerId, Guid userId, decimal amount, string pin, RequestOrigin origin)
    {
        var systemMax = limits.Value.SystemMaxTransactionLimit;
        if (amount <= 0 || amount > systemMax)
        {
            return new TransactionLimitResult(null, ErrorCodes.ValidationFailed);
        }

        // Lock order: PIN, customer.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var (error, remainingAttempts) = await pins.CheckAsync(transaction, userId, pin, origin);
        if (error is not null)
        {
            return new TransactionLimitResult(null, error, remainingAttempts);
        }

        var customer = (await db.LockCustomerAsync(customerId, CancellationToken.None))!;
        var isActive = customer.Status == CustomerStatus.Active;
        if (isActive)
        {
            var now = time.GetDatabaseNow();
            db.AuditLogs.Add(AuditLog.Create(
                AuditActions.TransactionLimitChanged, now, origin, userId, (nameof(Customer), customerId),
                new { from = customer.TransactionLimit, to = amount }));
            customer.TransactionLimit = amount;
            customer.UpdatedAt = now;
        }

        // Even without a new limit: the right PIN has reset the count.
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return isActive
            ? new TransactionLimitResult(new TransactionLimits(amount, systemMax), null)
            : new TransactionLimitResult(null, ErrorCodes.CustomerNotActive);
    }

    // EF can filter and sort by these properties, but not by those of a positional record.
    private sealed class Row
    {
        public required Customer Customer { get; init; }

        public required User User { get; init; }
    }
}
