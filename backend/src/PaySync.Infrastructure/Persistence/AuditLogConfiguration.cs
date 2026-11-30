using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Infrastructure.Auditing;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("audit_logs", table =>
            table.HasCheckConstraint("ck_audit_logs_entity", "num_nonnulls(entity_type, entity_id) IN (0, 2)"));

        builder.HasKey(a => a.Id).HasName("pk_audit_logs");
        builder.HasOne<User>().WithMany().HasForeignKey(a => a.ActorUserId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_audit_logs_users_actor_user_id");

        builder.Property(a => a.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(a => a.OccurredAt).HasColumnName("occurred_at");
        builder.Property(a => a.ActorUserId).HasColumnName("actor_user_id");
        builder.Property(a => a.Action).HasColumnName("action").HasMaxLength(60);
        builder.Property(a => a.EntityType).HasColumnName("entity_type").HasMaxLength(30);
        // Points to different tables, so it cannot be a foreign key.
        builder.Property(a => a.EntityId).HasColumnName("entity_id");
        builder.Property(a => a.Details).HasColumnName("details").HasColumnType("jsonb");
        builder.Property(a => a.TraceId).HasColumnName("trace_id").HasMaxLength(64);
        builder.Property(a => a.ClientIp).HasColumnName("client_ip");
    }
}
