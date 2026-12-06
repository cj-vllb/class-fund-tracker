using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// People page > "+ Add Admin": promotes existing active Members of this group to Admin.
// Reuses the main file's members: _db, _notifications, GetMembershipAsync, IsAdmin, CurrentUserId.
public partial class DashboardController
{
    // =====================================================================
    // ADD ADMIN  (POST /Dashboard/AddAdmins)
    // Only the group's Owner or an Admin (checked with the ROLE in the database, never the
    // Admin | Member view switch) may do this. Only active plain Members of the SAME group can
    // be promoted: an Owner stays Owner, Admins stay Admins, and nobody can be demoted here.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddAdmins(int id, List<int>? memberIds)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var back = RedirectToAction(nameof(People), new { id });

        if (!IsAdmin(membership))
        {
            TempData["Error"] = "Only the Owner or an Admin can add admins.";
            return back;
        }

        var wanted = (memberIds ?? new List<int>()).Distinct().ToList();
        if (wanted.Count == 0)
        {
            TempData["Error"] = "Select at least one member to add as an admin.";
            return back;
        }

        // Tracked rows, limited to THIS group and to plain active Members.
        var targets = await _db.GroupMembers
            .Include(m => m.User)
            .Where(m => m.GroupId == id
                        && m.IsActive
                        && m.Role == GroupRoles.Member
                        && wanted.Contains(m.GroupMemberId))
            .ToListAsync();

        if (targets.Count == 0)
        {
            TempData["Error"] = "None of the selected people can be made admins.";
            return back;
        }

        var userId = CurrentUserId;
        var now = DateTime.UtcNow;
        var actorName = await CurrentUserNameAsync();

        foreach (var target in targets)
        {
            target.Role = GroupRoles.Admin;

            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = id,
                UserId = userId,
                Action = "Promoted",
                EntityType = "Member",
                EntityId = target.GroupMemberId,
                Details = Truncate($"Made {target.User.FullName} an Admin.", 500),
                CreatedAt = now
            });

            _notifications.AddForUser(
                target.UserId, id, NotificationTypes.PromotedToAdmin,
                "You are now an Admin",
                $"{actorName} made you an Admin of \"{membership.Group.Name}\".",
                Url.Action(nameof(Index), "Dashboard", new { id }));
        }

        await _db.SaveChangesAsync();

        TempData["Success"] = targets.Count == 1
            ? $"{targets[0].User.FullName} is now an Admin."
            : $"{targets.Count} members are now Admins.";
        return back;
    }
}
