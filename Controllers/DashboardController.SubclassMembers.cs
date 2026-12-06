using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// "Select Members" for a Subclass: who is involved in it.
// Stored in FundMember. A Subclass with NO FundMember rows (created before this feature) involves
// every active member, so existing data keeps working without any data migration.
public partial class DashboardController
{
    // null = everybody is involved (no selection saved); otherwise the involved GroupMemberIds.
    private async Task<HashSet<int>?> InvolvedMemberIdsAsync(int fundId)
    {
        var ids = await _db.FundMembers
            .AsNoTracking()
            .Where(fm => fm.FundId == fundId)
            .Select(fm => fm.GroupMemberId)
            .ToListAsync();

        return ids.Count == 0 ? null : ids.ToHashSet();
    }

    private async Task<bool> IsInvolvedAsync(int fundId, int groupMemberId)
    {
        var involved = await InvolvedMemberIdsAsync(fundId);
        return involved == null || involved.Contains(groupMemberId);
    }

    // The rows of the "Select Members" popup for one group. fundId == null means a new Subclass.
    // selectedOverride is used when a form comes back after an error (keeps what the admin ticked).
    private async Task<List<MemberPickRowViewModel>> BuildMemberPickerAsync(
        int groupId, int? fundId, IEnumerable<int>? selectedOverride = null)
    {
        var members = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == groupId && m.IsActive)
            .Select(m => new { m.GroupMemberId, Name = m.User.FullName })
            .ToListAsync();

        HashSet<int>? current = null;
        HashSet<int> withPayments = new HashSet<int>();

        if (fundId != null)
        {
            current = await InvolvedMemberIdsAsync(fundId.Value);
            withPayments = (await _db.Contributions
                    .AsNoTracking()
                    .Where(c => c.Obligation.FundId == fundId.Value)
                    .Select(c => c.Obligation.GroupMemberId)
                    .Distinct()
                    .ToListAsync())
                .ToHashSet();
        }

        var chosen = selectedOverride?.ToHashSet();

        return members
            .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(m =>
            {
                var locked = withPayments.Contains(m.GroupMemberId);
                var selected = chosen != null
                    ? chosen.Contains(m.GroupMemberId)
                    : (current == null || current.Contains(m.GroupMemberId));

                return new MemberPickRowViewModel
                {
                    GroupMemberId = m.GroupMemberId,
                    Name = m.Name,
                    Locked = locked,
                    Selected = selected || locked
                };
            })
            .ToList();
    }

    // Keeps only ids that are ACTIVE members of THIS group (the ids come from the browser).
    private async Task<List<int>> ValidGroupMemberIdsAsync(int groupId, IEnumerable<int>? ids)
    {
        var wanted = (ids ?? Enumerable.Empty<int>()).Distinct().ToList();
        if (wanted.Count == 0)
        {
            return wanted;
        }

        return await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == groupId && m.IsActive && wanted.Contains(m.GroupMemberId))
            .Select(m => m.GroupMemberId)
            .ToListAsync();
    }
}
