using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassFundTracker.Migrations;

/// <inheritdoc />
public partial class _20261214091638_AddNotificationPreferences : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NotificationPreferences",
            columns: table => new
            {
                NotificationPreferenceId = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                GroupMemberId = table.Column<int>(type: "int", nullable: false),
                Type = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                IsEnabled = table.Column<bool>(type: "bit", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_NotificationPreferences", x => x.NotificationPreferenceId);
                table.ForeignKey(
                    name: "FK_NotificationPreferences_GroupMembers_GroupMemberId",
                    column: x => x.GroupMemberId,
                    principalTable: "GroupMembers",
                    principalColumn: "GroupMemberId",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_NotificationPreferences_GroupMemberId_Type",
            table: "NotificationPreferences",
            columns: new[] { "GroupMemberId", "Type" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "NotificationPreferences");
    }
}
