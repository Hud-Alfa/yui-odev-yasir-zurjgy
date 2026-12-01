using Microsoft.EntityFrameworkCore;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure.Customers;

internal static class CustomerLock
{
    /// <summary>Context müşteriyi henüz izlememeli, yoksa eski değerleri döndürür.</summary>
    public static async Task<Customer?> LockCustomerAsync(this PaySyncDbContext db, Guid id, CancellationToken ct) =>
        // "*" xmin gibi sistem kolonlarını almaz.
        (await db.Customers
            .FromSql($"SELECT *, xmin FROM customers WHERE id = {id} FOR NO KEY UPDATE")
            .ToListAsync(ct)).SingleOrDefault();
}
