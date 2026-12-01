using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Domain.Accounts;
using PaySync.Domain.Customers;

namespace PaySync.Infrastructure.Persistence;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts", table =>
        {
            table.HasCheckConstraint("ck_accounts_account_number", """account_number COLLATE "C" ~ '^[0-9]{12}$'""");
            table.HasCheckConstraint("ck_accounts_kind", "kind IN ('Customer', 'System')");
            table.HasCheckConstraint("ck_accounts_currency", "currency = 'TRY'");
            table.HasCheckConstraint("ck_accounts_status", "status IN ('Active', 'Passive', 'Closed')");
            // CHECK NULL'da da geçer, bu yüzden null olabilen her kolon ayrıca test edilir.
            // NaN her sayıdan büyük sıralanır, onun da ayrı testi gerekir.
            table.HasCheckConstraint(
                "ck_accounts_kind_fields",
                "(kind = 'Customer' AND customer_id IS NOT NULL AND balance IS NOT NULL AND balance >= 0 AND balance <> 'NaN'::numeric AND version IS NOT NULL AND version >= 0)"
                + " OR (kind = 'System' AND customer_id IS NULL AND balance IS NULL AND version IS NULL AND status = 'Active')");
            table.HasCheckConstraint(
                "ck_accounts_closure",
                "(status = 'Closed' AND closed_at IS NOT NULL AND balance IS NOT NULL AND balance = 0)"
                + " OR (status <> 'Closed' AND closed_at IS NULL)");
        });

        builder.HasKey(a => a.Id).HasName("pk_accounts");
        builder.HasIndex(a => a.AccountNumber).IsUnique().HasDatabaseName("uq_accounts_account_number");
        builder.HasIndex(a => a.Currency).IsUnique().HasFilter("kind = 'System'").HasDatabaseName("uq_accounts_system_currency");
        builder.HasIndex(a => new { a.CustomerId, a.CreatedAt, a.Id }).HasDatabaseName("ix_accounts_customer_id_created_at_id");
        builder.HasOne<Customer>().WithMany().HasForeignKey(a => a.CustomerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_accounts_customers_customer_id");

        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.AccountNumber).HasColumnName("account_number").HasMaxLength(12);
        builder.Property(a => a.Kind).HasColumnName("kind").HasConversion<string>().HasMaxLength(10);
        builder.Property(a => a.CustomerId).HasColumnName("customer_id");
        builder.Property(a => a.Currency).HasColumnName("currency").HasColumnType("character(3)");
        builder.Property(a => a.Balance).HasColumnName("balance").HasPrecision(19, 2);
        builder.Property(a => a.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(10);
        builder.Property(a => a.Version).HasColumnName("version");
        builder.Property(a => a.CreatedAt).HasColumnName("created_at");
        builder.Property(a => a.UpdatedAt).HasColumnName("updated_at");
        builder.Property(a => a.ClosedAt).HasColumnName("closed_at");
    }
}
