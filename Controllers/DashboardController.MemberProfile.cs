using ClassFundTracker.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.Controllers;

// People page > "View": a read-only profile card for one member of the group.
public partial class DashboardController
{
    // =====================================================================
    // MEMBER PROFILE  (GET /Dashboard/MemberProfile/{groupId}?memberId=...)
    // Only an ACTIVE member of this group may ask, and only about an active member of the SAME group.
    // Only public profile fields are returned: no email, no user id, no security data.
    // =====================================================================
    [HttpGet]
    public async Task<IActionResult> MemberProfile(int id, int memberId)
    {
        var membership = await GetMembershipAsync(id);
        if (membership == null)
        {
            return NotFound();
        }

        var person = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == id && m.GroupMemberId == memberId && m.IsActive)
            .Select(m => new
            {
                m.User.FullName,
                m.User.Nickname,
                m.User.ShortDescription,
                m.User.PositionDescription,
                m.User.Section,
                m.User.ProfileImagePath,
                m.Role,
                m.JoinedAt
            })
            .FirstOrDefaultAsync();

        if (person == null)
        {
            return NotFound();
        }

        return Json(new
        {
            fullName = person.FullName,
            nickname = person.Nickname,
            shortDescription = person.ShortDescription,
            position = person.PositionDescription,   // descriptive text only, never a permission
            section = person.Section,
            imageUrl = string.IsNullOrEmpty(person.ProfileImagePath) ? null : Url.Content("~/" + person.ProfileImagePath),
            role = person.Role,                       // the real group role (Owner / Admin / Member)
            joinedAt = person.JoinedAt.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")
        });
    }
}
