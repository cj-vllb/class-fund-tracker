using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// People page > "+ Add Admin": sets who is Admin: a ticked box = Admin, an un-ticked Admin box removes the role.
// Reuses the main file's members: _db, _notifications, GetMembershipAsync, IsAdmin, CurrentUserId.
public partial class DashboardController
{
    // =====================================================================
    // ADD ADMIN  (POST /Dashboard/AddAdmins)
    // Only the group's Owner or an Admin (checked with the ROLE in the database, never the
    // Admin | Member view switch) may do this. Only active Members/Admins of the SAME group are
    // touched: the Owner role can never be changed here, and nobody can demote themselves.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddAdmins(int id, List<int>? memberIds, List<int>? initialAdminIds)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var back = RedirectToAction(nameof(People), new { id });

        if (!IsAdmin(membership))
        {
            TempData["Error"] = "Only the Owner or an Admin can manage admins.";
            return back;
        }

        // memberIds = the boxes that are ticked. initialAdminIds = who was an Admin when the popup was drawn,
        // so only a box that was really un-ticked by this person demotes (never an Admin added meanwhile).
        var wanted = (memberIds ?? new List<int>()).Distinct().ToList();
        var initial = (initialAdminIds ?? new List<int>()).Distinct().ToList();

        // Tracked rows, limited to THIS group and to active Members/Admins. The Owner is never in this
        // query, so the Owner role can not be given, changed or removed here. Admins can not demote themselves.
        var userId = CurrentUserId;
        var targets = await _db.GroupMembers
            .Include(m => m.User)
            .Where(m => m.GroupId == id
                        && m.IsActive
                        && m.Role != GroupRoles.Owner
                        && m.UserId != userId
                        && (wanted.Contains(m.GroupMemberId) || initial.Contains(m.GroupMemberId)))
            .ToListAsync();

        var promote = targets.Where(m => m.Role == GroupRoles.Member && wanted.Contains(m.GroupMemberId)).ToList();
        var demote = targets.Where(m => m.Role == GroupRoles.Admin
                                        && !wanted.Contains(m.GroupMemberId)
                                        && initial.Contains(m.GroupMemberId)).ToList();

        if (promote.Count == 0 && demote.Count == 0)
        {
            TempData["Error"] = "No admin changes were made.";
            return back;
        }

        var now = DateTime.UtcNow;
        var actorName = await CurrentUserNameAsync();

        foreach (var target in promote)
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

        foreach (var target in demote)
        {
            target.Role = GroupRoles.Member;

            _db.ActivityLogs.Add(new ActivityLog
            {
                GroupId = id,
                UserId = userId,
                Action = "Demoted",
                EntityType = "Member",
                EntityId = target.GroupMemberId,
                Details = Truncate($"Removed {target.User.FullName} as an Admin.", 500),
                CreatedAt = now
            });

            _notifications.AddForUser(
                target.UserId, id, NotificationTypes.RemovedAsAdmin,
                "You are no longer an Admin",
                $"{actorName} removed you as an Admin of \"{membership.Group.Name}\".",
                Url.Action(nameof(Index), "Dashboard", new { id }));
        }

        await _db.SaveChangesAsync();

        var parts = new List<string>();
        if (promote.Count > 0) parts.Add(promote.Count == 1 ? $"{promote[0].User.FullName} is now an Admin" : $"{promote.Count} members are now Admins");
        if (demote.Count > 0) parts.Add(demote.Count == 1 ? $"{demote[0].User.FullName} is no longer an Admin" : $"{demote.Count} admins were removed");
        TempData["Success"] = string.Join(". ", parts) + ".";
        return back;
    }
}
