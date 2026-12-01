using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

internal sealed class SessionConfiguration : IEntityTypeConfiguration<Session>
{
    public void Configure(EntityTypeBuilder<Session> builder)
    {
        builder.ToTable("sessions", table =>
        {
            table.HasCheckConstraint("ck_sessions_expires_at", "expires_at > created_at");
            // CHECK NULL'da da geçer, bu yüzden reason için ayrı IS NOT NULL gerekir.
            table.HasCheckConstraint(
                "ck_sessions_revocation",
                "(revoked_at IS NULL AND revocation_reason IS NULL)"
                + " OR (revoked_at IS NOT NULL AND revocation_reason IS NOT NULL AND revocation_reason = 'Logout')");
        });

        builder.HasKey(s => s.Id).HasName("pk_sessions");
        builder.HasOne<User>().WithMany().HasForeignKey(s => s.UserId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_sessions_users_user_id");

        builder.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(s => s.UserId).HasColumnName("user_id");
        builder.Property(s => s.CreatedAt).HasColumnName("created_at");
        builder.Property(s => s.ExpiresAt).HasColumnName("expires_at");
        builder.Property(s => s.RevokedAt).HasColumnName("revoked_at");
        builder.Property(s => s.RevocationReason).HasColumnName("revocation_reason").HasMaxLength(30);
    }
}
