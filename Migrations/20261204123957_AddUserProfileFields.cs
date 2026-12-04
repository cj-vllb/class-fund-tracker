using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassFundTracker.Migrations;

/// <inheritdoc />
public partial class _20261204123957_AddUserProfileFields : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "ProfileImagePath",
            table: "AspNetUsers",
            type: "nvarchar(260)",
            maxLength: 260,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Section",
            table: "AspNetUsers",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ProfileImagePath",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "Section",
            table: "AspNetUsers");
    }
}
