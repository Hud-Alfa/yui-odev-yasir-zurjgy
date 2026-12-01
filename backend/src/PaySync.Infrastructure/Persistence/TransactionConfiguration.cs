using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Domain.Accounts;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

internal sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("transactions", table =>
        {
            table.HasCheckConstraint(
                "ck_transactions_reference_number",
                """reference_number COLLATE "C" ~ '^TRX-[0-9]{8}-[0-9A-HJKMNP-TV-Z]{12}$'""");
            table.HasCheckConstraint("ck_transactions_type", "type IN ('Deposit', 'Withdrawal', 'Transfer')");
            table.HasCheckConstraint("ck_transactions_status", "status IN ('Pending', 'Succeeded', 'Failed')");
            table.HasCheckConstraint("ck_transactions_request_hash", "octet_length(request_hash) = 32");
            table.HasCheckConstraint("ck_transactions_hash_version", "hash_version = 1");
            // NaN her sayıdan büyük sıralanır, ayrı testi gerekir.
            table.HasCheckConstraint("ck_transactions_amount", "amount > 0 AND amount <> 'NaN'::numeric");
            table.HasCheckConstraint("ck_transactions_currency", "currency = 'TRY'");
            // CHECK NULL'da da geçer, bu yüzden null olabilen her kolon ayrıca test edilir.
            table.HasCheckConstraint(
                "ck_transactions_type_accounts",
                "(type = 'Deposit' AND source_account_id IS NULL AND destination_account_id IS NOT NULL)"
                + " OR (type = 'Withdrawal' AND source_account_id IS NOT NULL AND destination_account_id IS NULL)"
                + " OR (type = 'Transfer' AND source_account_id IS NOT NULL AND destination_account_id IS NOT NULL"
                + " AND source_account_id <> destination_account_id)");
            table.HasCheckConstraint(
                "ck_transactions_type_request",
                "(type = 'Deposit' AND authorization_id IS NULL AND idempotency_key IS NOT NULL"
                + " AND idempotency_key COLLATE \"C\" ~ '^[!-~]{1,64}$')"
                + " OR (type IN ('Withdrawal', 'Transfer') AND authorization_id IS NOT NULL AND idempotency_key IS NULL)");
            table.HasCheckConstraint(
                "ck_transactions_status_fields",
                "(status = 'Pending' AND completed_at IS NULL AND error_code IS NULL)"
                + " OR (status = 'Succeeded' AND completed_at IS NOT NULL AND error_code IS NULL)"
                + " OR (status = 'Failed' AND completed_at IS NOT NULL AND error_code IS NOT NULL)");
        });

        builder.HasKey(t => t.Id).HasName("pk_transactions");
        builder.HasIndex(t => t.ReferenceNumber).IsUnique().HasDatabaseName("uq_transactions_reference_number");
        builder.HasIndex(t => t.AuthorizationId).IsUnique().HasDatabaseName("uq_transactions_authorization_id");
        builder.HasIndex(t => new { t.InitiatedByUserId, t.IdempotencyKey }).IsUnique()
            .HasDatabaseName("uq_transactions_initiated_by_user_id_idempotency_key");
        builder.HasIndex(t => new { t.CreatedAt, t.Id }).HasFilter("status = 'Pending'")
            .HasDatabaseName("ix_transactions_pending_created_at_id");
        builder.HasIndex(t => new { t.SourceAccountId, t.CreatedAt, t.Id })
            .HasDatabaseName("ix_transactions_source_account_id_created_at_id");
        builder.HasIndex(t => new { t.DestinationAccountId, t.CreatedAt, t.Id })
            .HasDatabaseName("ix_transactions_destination_account_id_created_at_id");
        builder.HasIndex(t => t.CreatedAt).HasDatabaseName("ix_transactions_created_at");
        builder.HasOne<User>().WithMany().HasForeignKey(t => t.InitiatedByUserId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transactions_users_initiated_by_user_id");
        builder.HasOne<PaymentAuthorization>().WithOne().HasForeignKey<Transaction>(t => t.AuthorizationId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_transactions_payment_authorizations_authorization_id");
        builder.HasOne<Account>().WithMany().HasForeignKey(t => t.SourceAccountId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transactions_accounts_source_account_id");
        builder.HasOne<Account>().WithMany().HasForeignKey(t => t.DestinationAccountId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_transactions_accounts_destination_account_id");

        builder.Property(t => t.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(t => t.ReferenceNumber).HasColumnName("reference_number").HasMaxLength(25);
        builder.Property(t => t.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(10);
        builder.Property(t => t.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(10);
        builder.Property(t => t.InitiatedByUserId).HasColumnName("initiated_by_user_id");
        builder.Property(t => t.AuthorizationId).HasColumnName("authorization_id");
        builder.Property(t => t.IdempotencyKey).HasColumnName("idempotency_key").HasMaxLength(64);
        builder.Property(t => t.RequestHash).HasColumnName("request_hash");
        builder.Property(t => t.HashVersion).HasColumnName("hash_version");
        builder.Property(t => t.SourceAccountId).HasColumnName("source_account_id");
        builder.Property(t => t.DestinationAccountId).HasColumnName("destination_account_id");
        builder.Property(t => t.Amount).HasColumnName("amount").HasPrecision(19, 2);
        builder.Property(t => t.Currency).HasColumnName("currency").HasColumnType("character(3)");
        builder.Property(t => t.Description).HasColumnName("description")
            .HasMaxLength(PaymentRules.MaxDescriptionLength);
        builder.Property(t => t.ErrorCode).HasColumnName("error_code").HasMaxLength(50);
        builder.Property(t => t.CreatedAt).HasColumnName("created_at");
        builder.Property(t => t.CompletedAt).HasColumnName("completed_at");
    }
}
