using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Domain.Accounts;
using PaySync.Domain.Payments;

namespace PaySync.Infrastructure.Persistence;

internal sealed class LedgerEntryConfiguration : IEntityTypeConfiguration<LedgerEntry>
{
    public void Configure(EntityTypeBuilder<LedgerEntry> builder)
    {
        builder.ToTable("ledger_entries", table =>
        {
            table.HasCheckConstraint("ck_ledger_entries_direction", "direction IN ('Debit', 'Credit')");
            // NaN her sayıdan büyük sıralanır, ayrı testi gerekir.
            table.HasCheckConstraint("ck_ledger_entries_amount", "amount > 0 AND amount <> 'NaN'::numeric");
            table.HasCheckConstraint(
                "ck_ledger_entries_balance_after",
                "balance_after IS NULL OR (balance_after >= 0 AND balance_after <> 'NaN'::numeric)");
            table.HasCheckConstraint(
                "ck_ledger_entries_account_version", "account_version IS NULL OR account_version > 0");
            table.HasCheckConstraint(
                "ck_ledger_entries_customer_fields", "num_nonnulls(balance_after, account_version) IN (0, 2)");
        });

        builder.HasKey(e => e.Id).HasName("pk_ledger_entries");
        builder.HasIndex(e => new { e.TransactionId, e.Direction }).IsUnique()
            .HasDatabaseName("uq_ledger_entries_transaction_id_direction");
        builder.HasIndex(e => new { e.AccountId, e.AccountVersion }).IsUnique()
            .HasDatabaseName("uq_ledger_entries_account_id_account_version");
        builder.HasIndex(e => new { e.AccountId, e.PostedAt })
            .HasDatabaseName("ix_ledger_entries_account_id_posted_at");
        builder.HasIndex(e => e.PostedAt).HasDatabaseName("ix_ledger_entries_posted_at");
        builder.HasOne<Transaction>().WithMany().HasForeignKey(e => e.TransactionId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_ledger_entries_transactions_transaction_id");
        builder.HasOne<Account>().WithMany().HasForeignKey(e => e.AccountId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_ledger_entries_accounts_account_id");

        builder.Property(e => e.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(e => e.TransactionId).HasColumnName("transaction_id");
        builder.Property(e => e.AccountId).HasColumnName("account_id");
        builder.Property(e => e.Direction).HasColumnName("direction").HasConversion<string>().HasMaxLength(6);
        builder.Property(e => e.Amount).HasColumnName("amount").HasPrecision(19, 2);
        builder.Property(e => e.BalanceAfter).HasColumnName("balance_after").HasPrecision(19, 2);
        builder.Property(e => e.AccountVersion).HasColumnName("account_version");
        builder.Property(e => e.PostedAt).HasColumnName("posted_at");
    }
}
