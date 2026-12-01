using Microsoft.EntityFrameworkCore;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Customers;

internal static class CustomerLock
{
    /// <summary>The context must not track the customer yet, or it would return the older values.</summary>
    public static async Task<Customer?> LockCustomerAsync(this PaySyncDbContext db, Guid id, CancellationToken ct) =>
        // "*" leaves out system columns such as xmin.
        (await db.Customers
            .FromSql($"SELECT *, xmin FROM customers WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
}
