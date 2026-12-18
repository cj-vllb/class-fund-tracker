using ClassFundTracker.Models;
using ClassFundTracker.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// Details page > "Change code". Reuses _db, GetMembershipAsync, IsAdmin, CurrentUserId (DashboardController.cs)
// and WantsJson (DashboardController.NotificationSettings.cs).
public partial class DashboardController
{
    // =====================================================================
    // REGENERATE JOIN CODE  (POST /Dashboard/RegenerateJoinCode/{groupId})
    // Owner or Admin of THIS group only, decided by the role in the database (never the Admin | Member view switch).
    // The group gets a new unique code; the old one stops working at once because GroupController.Join looks
    // groups up by their current code. Active memberships are not touched.
    // Removed members: GroupMember.RemovedAt blocks them from rejoining with the code that existed when they were
    // removed. A new code is the Owner/Admin's decision to let them in again, so the same save clears RemovedAt for
    // this group's removed members: they can join with the NEW code (the old code no longer exists for anyone).
    // Someone removed after this change is blocked again until the next new code. The details page calls this with fetch and gets JSON;
    // a plain form post (no JavaScript) is redirected back to the page with a message.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RegenerateJoinCode(int id)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        if (!IsAdmin(membership))
        {
            return WantsJson()
                ? StatusCode(StatusCodes.Status403Forbidden, new { success = false, error = "Only the group owner and admins can change the join code." })
                : StatusCode(StatusCodes.Status403Forbidden);
        }

        // Tracked copy (GetMembershipAsync is read-only). Not in Trash, same as GetMembershipAsync.
        var group = await _db.Groups.FirstOrDefaultAsync(g => g.GroupId == id && g.DeletedAt == null);
        if (group == null)
        {
            return NotFound();
        }

        // Removed members of THIS group only (tracked, so they are saved by the same SaveChanges as the new code:
        // either both happen or neither). Rows are only updated, never deleted; the "Removed" activity log entries stay.
        var removedMembers = await _db.GroupMembers
            .Where(m => m.GroupId == id && m.RemovedAt != null)
            .ToListAsync();
        foreach (var removed in removedMembers)
        {
            removed.RemovedAt = null;
        }

        var details = "Changed the group's join code. The previous code no longer works.";
        if (removedMembers.Count > 0)
        {
            details += removedMembers.Count == 1
                ? " 1 removed member can rejoin with the new code."
                : $" {removedMembers.Count} removed members can rejoin with the new code.";
        }

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = id,
            UserId = CurrentUserId,
            Action = "Updated",
            EntityType = "Group",
            EntityId = id,
            Details = details,
            CreatedAt = DateTime.UtcNow
        });

        // Groups.JoinCode is unique: if another request took the same code between the check and the save,
        // the save fails and a fresh code is tried. The activity log row and the RemovedAt changes are saved once,
        // with the code that sticks; if no code can be saved, none of them is.
        string? newCode = null;
        for (var attempt = 0; attempt < 3 && newCode == null; attempt++)
        {
            string candidate;
            try
            {
                candidate = await JoinCodeGenerator.GenerateUniqueAsync(_db);
            }
            catch (InvalidOperationException)
            {
                break;   // no free code found: reported below
            }

            group.JoinCode = candidate;
            try
            {
                await _db.SaveChangesAsync();
                newCode = candidate;
            }
            catch (DbUpdateException)
            {
                // Code taken meanwhile (unique index): the loop tries another one.
            }
        }

        if (newCode == null)
        {
            _db.ChangeTracker.Clear();
            const string failed = "We couldn't change the join code. Please try again.";
            if (WantsJson())
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new { success = false, error = failed });
            }

            TempData["Error"] = failed;
            return RedirectToAction(nameof(Details), new { id });
        }

        const string done = "Join code changed. The old code no longer works.";
        if (WantsJson())
        {
            return Json(new { success = true, message = done, joinCode = newCode });
        }

        TempData["Success"] = done;
        return RedirectToAction(nameof(Details), new { id });
    }
}
