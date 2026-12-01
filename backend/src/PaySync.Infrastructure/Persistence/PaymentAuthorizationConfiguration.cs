using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Domain.Accounts;
using PaySync.Domain.Payments;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

internal sealed class PaymentAuthorizationConfiguration : IEntityTypeConfiguration<PaymentAuthorization>
{
    public void Configure(EntityTypeBuilder<PaymentAuthorization> builder)
    {
        builder.ToTable("payment_authorizations", table =>
        {
            table.HasCheckConstraint("ck_payment_authorizations_type", "type IN ('Withdrawal', 'Transfer')");
            // A check also passes on NULL, so every nullable column is tested explicitly.
            table.HasCheckConstraint(
                "ck_payment_authorizations_type_fields",
                "(type = 'Withdrawal' AND destination_account_id IS NULL AND recipient_masked_name IS NULL)"
                + " OR (type = 'Transfer' AND destination_account_id IS NOT NULL"
                + " AND destination_account_id <> source_account_id AND recipient_masked_name IS NOT NULL)");
            // NaN sorts above every number, so it needs its own test.
            table.HasCheckConstraint("ck_payment_authorizations_amount", "amount > 0 AND amount <> 'NaN'::numeric");
            table.HasCheckConstraint("ck_payment_authorizations_currency", "currency = 'TRY'");
            table.HasCheckConstraint("ck_payment_authorizations_details_hash", "octet_length(details_hash) = 32");
            table.HasCheckConstraint("ck_payment_authorizations_hash_version", "hash_version = 1");
            table.HasCheckConstraint("ck_payment_authorizations_expires_at", "expires_at > created_at");
            table.HasCheckConstraint(
                "ck_payment_authorizations_consumed_at", "consumed_at IS NULL OR consumed_at < expires_at");
        });

        builder.HasKey(a => a.Id).HasName("pk_payment_authorizations");
        builder.HasOne<User>().WithMany().HasForeignKey(a => a.UserId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_payment_authorizations_users_user_id");
        builder.HasOne<Account>().WithMany().HasForeignKey(a => a.SourceAccountId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_payment_authorizations_accounts_source_account_id");
        builder.HasOne<Account>().WithMany().HasForeignKey(a => a.DestinationAccountId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("fk_payment_authorizations_accounts_destination_account_id");

        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.UserId).HasColumnName("user_id");
        builder.Property(a => a.Type).HasColumnName("type").HasConversion<string>().HasMaxLength(10);
        builder.Property(a => a.SourceAccountId).HasColumnName("source_account_id");
        builder.Property(a => a.DestinationAccountId).HasColumnName("destination_account_id");
        builder.Property(a => a.RecipientMaskedName).HasColumnName("recipient_masked_name").HasMaxLength(210);
        builder.Property(a => a.Amount).HasColumnName("amount").HasPrecision(19, 2);
        builder.Property(a => a.Currency).HasColumnName("currency").HasColumnType("character(3)");
        builder.Property(a => a.Description).HasColumnName("description")
            .HasMaxLength(PaymentRules.MaxDescriptionLength);
        builder.Property(a => a.DetailsHash).HasColumnName("details_hash");
        builder.Property(a => a.HashVersion).HasColumnName("hash_version");
        builder.Property(a => a.CreatedAt).HasColumnName("created_at");
        builder.Property(a => a.ExpiresAt).HasColumnName("expires_at");
        builder.Property(a => a.ConsumedAt).HasColumnName("consumed_at");
    }
}
