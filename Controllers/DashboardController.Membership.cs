using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// People page > "Remove". Reuses the main file's members: _db, _notifications, GetMembershipAsync, IsAdmin, CurrentUserId.
public partial class DashboardController
{
    // =====================================================================
    // REMOVE MEMBER  (POST /Dashboard/RemoveMember/{groupId}, memberId in the form)
    // The signed-in user's ROLE in the database decides (never the Admin | Member view switch):
    //   Owner : can remove Members and Admins (never themselves: the Owner can't leave while owning the group).
    //   Admin : can remove Members only (not another Admin, not the Owner).
    //   Member: nothing.
    // The target is looked up INSIDE this group (GroupId = id), so a changed memberId can't reach another group.
    // Nothing is deleted: the membership is switched off, so the person's contributions, payments and
    // transactions stay in the group's records.
    // =====================================================================
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveMember(int id, int memberId)
    {
        var actor = await GetMembershipAsync(id);
        if (actor == null)
        {
            return NotFound();
        }

        var back = RedirectToAction(nameof(People), new { id });

        if (!IsAdmin(actor))
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        var target = await _db.GroupMembers
            .Include(m => m.User)
            .FirstOrDefaultAsync(m => m.GroupMemberId == memberId && m.GroupId == id && m.IsActive);
        if (target == null)
        {
            TempData["Error"] = "That member is no longer in this group.";
            return back;
        }

        var userId = CurrentUserId;

        if (target.UserId == userId)
        {
            TempData["Error"] = "You can't remove yourself here. Use Leave Group instead.";
            return back;
        }

        if (target.Role == GroupRoles.Owner)
        {
            TempData["Error"] = "The group owner can't be removed.";
            return back;
        }

        if (!GroupMembershipRules.CanRemove(actor.Role, target.Role, isSamePerson: false))
        {
            TempData["Error"] = target.Role == GroupRoles.Admin
                ? "Only the group owner can remove an administrator."
                : "You don't have permission to remove this member.";
            return back;
        }

        if (!await GroupMembershipRules.HasOtherManagerAsync(_db, id, new[] { target.GroupMemberId }))
        {
            TempData["Error"] = "This person can't be removed because nobody else could manage the group.";
            return back;
        }

        var name = target.User.FullName;
        var now = DateTime.UtcNow;

        target.IsActive = false;
        target.IsArchived = false;
        target.Role = GroupRoles.Member;
        // Remembered on the membership row (never deleted), so GroupController.Join refuses this person for this
        // group until an Owner/Admin creates a new join code (RegenerateJoinCode clears it). Leaving voluntarily does not set it.
        target.RemovedAt = now;

        _db.ActivityLogs.Add(new ActivityLog
        {
            GroupId = id,
            UserId = userId,
            Action = "Removed",
            EntityType = "Member",
            EntityId = target.GroupMemberId,
            Details = Truncate($"Removed {name} from the group.", 500),
            CreatedAt = now
        });

        // The removed person can no longer open this group (so a notification to them would stay hidden).
        // The Owner hears about removals made by an Admin.
        if (actor.Role != GroupRoles.Owner)
        {
            await _notifications.AddForGroupOwnerAsync(
                id, new[] { userId }, NotificationTypes.MemberRemoved,
                "A member was removed",
                $"{await CurrentUserNameAsync()} removed {name} from \"{actor.Group.Name}\".",
                Url.Action(nameof(People), "Dashboard", new { id }));
        }

        await _db.SaveChangesAsync();

        TempData["Success"] = $"{name} was removed from the group.";
        return back;
    }
}
