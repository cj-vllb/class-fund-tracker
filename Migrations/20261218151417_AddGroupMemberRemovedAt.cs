using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassFundTracker.Migrations;

/// <inheritdoc />
public partial class _20261218151417_AddGroupMemberRemovedAt : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "RemovedAt",
            table: "GroupMembers",
            type: "datetime2",
            nullable: true);

        // Backfill: people removed by an Owner/Admin before this column existed. Only an INACTIVE membership whose
        // latest member-leaves-the-group entry in the activity log is "Removed" (not "Left") is marked, with the time
        // of that entry. Someone removed, re-admitted and later leaving on their own stays unmarked. Only the new
        // column is written; no row is deleted or otherwise changed.
        // Wrapped in EXEC so SQL Server compiles the UPDATE only when it runs, after RemovedAt exists: the idempotent
        // script puts ALTER TABLE and this UPDATE in one batch, which would otherwise fail with "Invalid column name".
        // Inside EXEC(N'...') every single quote is doubled.
        migrationBuilder.Sql(@"EXEC(N'
UPDATE gm
SET gm.RemovedAt = lastExit.CreatedAt
FROM GroupMembers AS gm
CROSS APPLY (
    SELECT TOP (1) a.Action, a.CreatedAt
    FROM ActivityLogs AS a
    WHERE a.GroupId = gm.GroupId
      AND a.EntityType = N''Member''
      AND a.EntityId = gm.GroupMemberId
      AND a.Action IN (N''Removed'', N''Left'')
    ORDER BY a.CreatedAt DESC, a.ActivityLogId DESC
) AS lastExit
WHERE gm.IsActive = 0
  AND gm.RemovedAt IS NULL
  AND lastExit.Action = N''Removed'';
')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RemovedAt",
            table: "GroupMembers");
    }
}
