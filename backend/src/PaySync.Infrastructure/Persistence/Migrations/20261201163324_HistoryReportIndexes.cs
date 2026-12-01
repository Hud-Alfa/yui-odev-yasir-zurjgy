using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PaySync.Infrastructure.Persistence.Migrations;

/// <inheritdoc />
public partial class HistoryReportIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_transactions_created_at",
            table: "transactions",
            column: "created_at");

        migrationBuilder.CreateIndex(
            name: "ix_transactions_destination_account_id_created_at_id",
            table: "transactions",
            columns: new[] { "destination_account_id", "created_at", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_transactions_source_account_id_created_at_id",
            table: "transactions",
            columns: new[] { "source_account_id", "created_at", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_ledger_entries_account_id_posted_at",
            table: "ledger_entries",
            columns: new[] { "account_id", "posted_at" });

        migrationBuilder.CreateIndex(
            name: "ix_ledger_entries_posted_at",
            table: "ledger_entries",
            column: "posted_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_transactions_created_at",
            table: "transactions");

        migrationBuilder.DropIndex(
            name: "ix_transactions_destination_account_id_created_at_id",
            table: "transactions");

        migrationBuilder.DropIndex(
            name: "ix_transactions_source_account_id_created_at_id",
            table: "transactions");

        migrationBuilder.DropIndex(
            name: "ix_ledger_entries_account_id_posted_at",
            table: "ledger_entries");

        migrationBuilder.DropIndex(
            name: "ix_ledger_entries_posted_at",
            table: "ledger_entries");
    }
}
