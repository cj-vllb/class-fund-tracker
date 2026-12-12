using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassFundTracker.Migrations;

/// <inheritdoc />
public partial class _20261212090000_AddProfileFieldsAndGroupAcademicInfo : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Nickname",
            table: "AspNetUsers",
            type: "nvarchar(50)",
            maxLength: 50,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PositionDescription",
            table: "AspNetUsers",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ShortDescription",
            table: "AspNetUsers",
            type: "nvarchar(300)",
            maxLength: 300,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AcademicYear",
            table: "Groups",
            type: "nvarchar(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "SemesterLabel",
            table: "Groups",
            type: "nvarchar(30)",
            maxLength: 30,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Nickname",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "PositionDescription",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "ShortDescription",
            table: "AspNetUsers");

        migrationBuilder.DropColumn(
            name: "AcademicYear",
            table: "Groups");

        migrationBuilder.DropColumn(
            name: "SemesterLabel",
            table: "Groups");
    }
}
