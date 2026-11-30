using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

internal sealed class VerificationCodeConfiguration : IEntityTypeConfiguration<VerificationCode>
{
    public void Configure(EntityTypeBuilder<VerificationCode> builder)
    {
        builder.ToTable("verification_codes", table =>
        {
            table.HasCheckConstraint("ck_verification_codes_purpose", "purpose IN ('EmailVerification', 'PinSetup')");
            table.HasCheckConstraint("ck_verification_codes_code_hash", "octet_length(code_hash) = 32");
            table.HasCheckConstraint("ck_verification_codes_failed_attempts", "failed_attempts BETWEEN 0 AND 5");
            table.HasCheckConstraint("ck_verification_codes_expires_at", "expires_at > created_at");
            table.HasCheckConstraint("ck_verification_codes_end", "consumed_at IS NULL OR invalidated_at IS NULL");
        });

        builder.HasKey(c => c.Id).HasName("pk_verification_codes");
        builder.HasIndex(c => new { c.UserId, c.Purpose }).IsUnique()
            .HasFilter("consumed_at IS NULL AND invalidated_at IS NULL")
            .HasDatabaseName("uq_verification_codes_active");
        builder.HasIndex(c => new { c.UserId, c.Purpose, c.CreatedAt })
            .HasDatabaseName("ix_verification_codes_user_id_purpose_created_at");
        builder.HasOne<User>().WithMany().HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_verification_codes_users_user_id");

        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.UserId).HasColumnName("user_id");
        builder.Property(c => c.Purpose).HasColumnName("purpose").HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.CodeHash).HasColumnName("code_hash");
        builder.Property(c => c.CodeKeyId).HasColumnName("code_key_id").HasMaxLength(32);
        builder.Property(c => c.FailedAttempts).HasColumnName("failed_attempts").HasDefaultValue((short)0);
        builder.Property(c => c.CreatedAt).HasColumnName("created_at");
        builder.Property(c => c.ExpiresAt).HasColumnName("expires_at");
        builder.Property(c => c.ConsumedAt).HasColumnName("consumed_at");
        builder.Property(c => c.InvalidatedAt).HasColumnName("invalidated_at");
    }
}
