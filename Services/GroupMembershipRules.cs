using ClassFundTracker.Data;
using ClassFundTracker.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Services
{
    // The membership rules in ONE place, so "leave group", "remove member" and "manage administrators"
    // can never disagree. A membership is never deleted: it is switched off (IsActive = false). That keeps
    // every obligation, contribution and transaction linked to the member, and joining again with the
    // group's code simply reactivates the same row.
    public static class GroupMembershipRules
    {
        // Who may remove whom. The Owner can never be removed; Admins only by the Owner; Members by the Owner or an Admin.
        public static bool CanRemove(string actorRole, string targetRole, bool isSamePerson)
        {
            if (isSamePerson || targetRole == GroupRoles.Owner)
            {
                return false;
            }

            if (targetRole == GroupRoles.Admin)
            {
                return actorRole == GroupRoles.Owner;
            }

            return actorRole == GroupRoles.Owner || actorRole == GroupRoles.Admin;
        }

        // True when, after the given memberships stop being managers, somebody active with the
        // Owner or Admin role is still left in the group.
        public static Task<bool> HasOtherManagerAsync(ApplicationDbContext db, int groupId, IEnumerable<int> excludedMemberIds)
        {
            var excluded = excludedMemberIds.ToList();

            return db.GroupMembers.AnyAsync(m => m.GroupId == groupId
                                                 && m.IsActive
                                                 && (m.Role == GroupRoles.Owner || m.Role == GroupRoles.Admin)
                                                 && !excluded.Contains(m.GroupMemberId));
        }
    }
}
