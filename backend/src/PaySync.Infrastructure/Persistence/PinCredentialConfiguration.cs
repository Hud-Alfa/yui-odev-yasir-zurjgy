using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

internal sealed class PinCredentialConfiguration : IEntityTypeConfiguration<PinCredential>
{
    public void Configure(EntityTypeBuilder<PinCredential> builder)
    {
        builder.ToTable("pin_credentials", table =>
        {
            table.HasCheckConstraint("ck_pin_credentials_failed_attempts", "failed_attempts >= 0");
            table.HasCheckConstraint(
                "ck_pin_credentials_state",
                "(pin_hash IS NULL AND pin_key_id IS NULL AND changed_at IS NULL AND locked_at IS NULL AND failed_attempts = 0)"
                + " OR (pin_hash IS NOT NULL AND pin_key_id IS NOT NULL AND changed_at IS NOT NULL)");
        });

        builder.HasKey(p => p.UserId).HasName("pk_pin_credentials");
        builder.HasOne<User>().WithOne().HasForeignKey<PinCredential>(p => p.UserId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_pin_credentials_users_user_id");

        builder.Property(p => p.UserId).HasColumnName("user_id").ValueGeneratedNever();
        builder.Property(p => p.PinHash).HasColumnName("pin_hash");
        builder.Property(p => p.PinKeyId).HasColumnName("pin_key_id").HasMaxLength(32);
        builder.Property(p => p.FailedAttempts).HasColumnName("failed_attempts").HasDefaultValue((short)0);
        builder.Property(p => p.LockedAt).HasColumnName("locked_at");
        builder.Property(p => p.ChangedAt).HasColumnName("changed_at");
    }
}
