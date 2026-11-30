using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Domain.Customers;
using PaySync.Infrastructure.Identity;

namespace PaySync.Infrastructure.Persistence;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.ToTable("users", table =>
        {
            table.HasCheckConstraint(
                "ck_users_role",
                "(role = 'Customer' AND customer_id IS NOT NULL) OR (role = 'Admin' AND customer_id IS NULL)");
            table.HasCheckConstraint("ck_users_normalized_names", "normalized_user_name = normalized_email");
            table.HasCheckConstraint("ck_users_access_failed_count", "access_failed_count >= 0");
        });

        builder.HasKey(u => u.Id).HasName("pk_users");
        builder.HasIndex(u => u.CustomerId).IsUnique().HasDatabaseName("uq_users_customer_id");
        builder.HasIndex(u => u.NormalizedUserName).IsUnique().HasDatabaseName("uq_users_normalized_user_name");
        builder.HasIndex(u => u.NormalizedEmail).IsUnique().HasDatabaseName("uq_users_normalized_email");
        builder.HasOne<Customer>().WithOne().HasForeignKey<User>(u => u.CustomerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_users_customers_customer_id");

        // Identity configures these three with cascading deletes.
        builder.HasMany<IdentityUserClaim<Guid>>().WithOne().HasForeignKey(c => c.UserId).IsRequired()
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_user_claims_users_user_id");
        builder.HasMany<IdentityUserLogin<Guid>>().WithOne().HasForeignKey(l => l.UserId).IsRequired()
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_user_logins_users_user_id");
        builder.HasMany<IdentityUserToken<Guid>>().WithOne().HasForeignKey(t => t.UserId).IsRequired()
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_user_tokens_users_user_id");

        builder.Property(u => u.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(u => u.PasswordHash).HasColumnName("password_hash").IsRequired();
        builder.Property(u => u.SecurityStamp).HasColumnName("security_stamp").IsRequired();
        builder.Property(u => u.ConcurrencyStamp).HasColumnName("concurrency_stamp").IsRequired();
        builder.Property(u => u.LockoutEnd).HasColumnName("lockout_end");
        builder.Property(u => u.LockoutEnabled).HasColumnName("lockout_enabled");
        builder.Property(u => u.AccessFailedCount).HasColumnName("access_failed_count");
        builder.Property(u => u.EmailConfirmed).HasColumnName("email_confirmed");
        builder.Property(u => u.PhoneNumber).HasColumnName("phone_number");
        builder.Property(u => u.PhoneNumberConfirmed).HasColumnName("phone_number_confirmed");
        builder.Property(u => u.TwoFactorEnabled).HasColumnName("two_factor_enabled");

        // Identity marks every column as modified on update, but the app role may not update
        // these. Ignore leaves them out of the statement; Throw would break every update.
        Fixed(builder.Property(u => u.CustomerId).HasColumnName("customer_id"));
        Fixed(builder.Property(u => u.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(10));
        Fixed(builder.Property(u => u.UserName).HasColumnName("user_name").HasMaxLength(256).IsRequired());
        Fixed(builder.Property(u => u.NormalizedUserName).HasColumnName("normalized_user_name").HasMaxLength(256).IsRequired());
        Fixed(builder.Property(u => u.Email).HasColumnName("email").HasMaxLength(256).IsRequired());
        Fixed(builder.Property(u => u.NormalizedEmail).HasColumnName("normalized_email").HasMaxLength(256).IsRequired());
    }

    private static void Fixed<T>(PropertyBuilder<T> property) =>
        property.Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Ignore);
}
