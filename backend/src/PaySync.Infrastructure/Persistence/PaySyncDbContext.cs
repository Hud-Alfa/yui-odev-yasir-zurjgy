using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using PaySync.Domain.Accounts;
using PaySync.Domain.Customers;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

public sealed class PaySyncDbContext(DbContextOptions<PaySyncDbContext> options)
    : IdentityUserContext<User, Guid>(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<Session> Sessions => Set<Session>();

    public DbSet<VerificationCode> VerificationCodes => Set<VerificationCode>();

    public DbSet<PinCredential> PinCredentials => Set<PinCredential>();

    public DbSet<PaymentAuthorization> PaymentAuthorizations => Set<PaymentAuthorization>();

    public DbSet<Transaction> Transactions => Set<Transaction>();

    public DbSet<LedgerEntry> LedgerEntries => Set<LedgerEntry>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        // Ana satırlar silinmez; foreign key'e yalnızca sorgu gerektirirse indeks verilir.
        configurationBuilder.Conventions.Remove<ForeignKeyIndexConvention>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(PaySyncDbContext).Assembly);
    }
}
