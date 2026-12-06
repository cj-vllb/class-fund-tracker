using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassFundTracker.Migrations;

/// <inheritdoc />
public partial class _20261206120000_AddTransactionPayerFields : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PaidById",
            table: "FinancialTransactions",
            type: "nvarchar(450)",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PaidByName",
            table: "FinancialTransactions",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_FinancialTransactions_PaidById",
            table: "FinancialTransactions",
            column: "PaidById");

        migrationBuilder.AddForeignKey(
            name: "FK_FinancialTransactions_AspNetUsers_PaidById",
            table: "FinancialTransactions",
            column: "PaidById",
            principalTable: "AspNetUsers",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_FinancialTransactions_AspNetUsers_PaidById",
            table: "FinancialTransactions");

        migrationBuilder.DropIndex(
            name: "IX_FinancialTransactions_PaidById",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "PaidByName",
            table: "FinancialTransactions");

        migrationBuilder.DropColumn(
            name: "PaidById",
            table: "FinancialTransactions");
    }
}
