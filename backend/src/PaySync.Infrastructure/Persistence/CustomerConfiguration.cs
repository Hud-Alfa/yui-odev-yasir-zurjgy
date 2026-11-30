using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PaySync.Domain.Customers;

namespace PaySync.Infrastructure.Persistence;

internal sealed class CustomerConfiguration : IEntityTypeConfiguration<Customer>
{
    public void Configure(EntityTypeBuilder<Customer> builder)
    {
        // COLLATE "C" keeps the regex ranges independent of the database locale.
        builder.ToTable("customers", table =>
        {
            table.HasCheckConstraint("ck_customers_customer_number", """customer_number COLLATE "C" ~ '^[1-9][0-9]{9}$'""");
            table.HasCheckConstraint("ck_customers_first_name", "btrim(first_name) <> ''");
            table.HasCheckConstraint("ck_customers_last_name", "btrim(last_name) <> ''");
            table.HasCheckConstraint("ck_customers_phone", """phone IS NULL OR phone COLLATE "C" ~ '^[+][1-9][0-9]{7,14}$'""");
            table.HasCheckConstraint("ck_customers_status", "status IN ('PendingApproval', 'Active', 'Rejected', 'Suspended')");
            // PostgreSQL sorts NaN above every number, so a lower bound alone lets it through.
            table.HasCheckConstraint(
                "ck_customers_transaction_limit",
                "transaction_limit IS NULL OR (transaction_limit > 0 AND transaction_limit <> 'NaN'::numeric)");
        });

        builder.HasKey(c => c.Id).HasName("pk_customers");
        builder.HasIndex(c => c.CustomerNumber).IsUnique().HasDatabaseName("uq_customers_customer_number");
        builder.HasIndex(c => new { c.Status, c.CreatedAt, c.Id }).HasDatabaseName("ix_customers_status_created_at_id");

        builder.Property(c => c.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(c => c.CustomerNumber).HasColumnName("customer_number").HasMaxLength(10);
        builder.Property(c => c.FirstName).HasColumnName("first_name").HasMaxLength(100);
        builder.Property(c => c.LastName).HasColumnName("last_name").HasMaxLength(100);
        builder.Property(c => c.Phone).HasColumnName("phone").HasMaxLength(16);
        builder.Property(c => c.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(20);
        builder.Property(c => c.TransactionLimit).HasColumnName("transaction_limit").HasPrecision(19, 2);
        builder.Property(c => c.CreatedAt).HasColumnName("created_at");
        builder.Property(c => c.UpdatedAt).HasColumnName("updated_at");

        // PostgreSQL system column, not part of the table definition.
        builder.Property<uint>("xmin").IsRowVersion();
    }
}
