using Microsoft.EntityFrameworkCore;
using PaySync.Domain.Accounts;
using PaySync.Domain.Customers;

namespace PaySync.Infrastructure.Persistence;

public sealed class PaySyncDbContext(DbContextOptions<PaySyncDbContext> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Account> Accounts => Set<Account>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PaySyncDbContext).Assembly);
}
