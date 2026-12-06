using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassFundTracker.Migrations;

/// <inheritdoc />
public partial class _20261206135338_AddFundMembers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FundMembers",
            columns: table => new
            {
                FundMemberId = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                FundId = table.Column<int>(type: "int", nullable: false),
                GroupMemberId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FundMembers", x => x.FundMemberId);
                table.ForeignKey(
                    name: "FK_FundMembers_Funds_FundId",
                    column: x => x.FundId,
                    principalTable: "Funds",
                    principalColumn: "FundId",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_FundMembers_GroupMembers_GroupMemberId",
                    column: x => x.GroupMemberId,
                    principalTable: "GroupMembers",
                    principalColumn: "GroupMemberId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_FundMembers_FundId_GroupMemberId",
            table: "FundMembers",
            columns: new[] { "FundId", "GroupMemberId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FundMembers_GroupMemberId",
            table: "FundMembers",
            column: "GroupMemberId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FundMembers");
    }
}
