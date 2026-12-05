using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.ViewComponents;

// The "Admin | Member" switch in the dashboard header, beside the notification bell.
// It renders ONLY for an Owner/Admin of the group; for an ordinary Member it renders nothing.
// Use it in a layout with:  @await Component.InvokeAsync("ViewToggle", new { groupId = 5 })
public class ViewToggleViewComponent : ViewComponent
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;

    public ViewToggleViewComponent(ApplicationDbContext db, UserManager<ApplicationUser> users)
    {
        _db = db;
        _users = users;
    }

    public async Task<IViewComponentResult> InvokeAsync(int groupId)
    {
        if (groupId <= 0 || UserClaimsPrincipal.Identity?.IsAuthenticated != true)
            return Content(string.Empty);

        var userId = _users.GetUserId(UserClaimsPrincipal);
        if (userId == null)
            return Content(string.Empty);

        // The role always comes from the database, never from the cookie.
        var role = await _db.GroupMembers
            .AsNoTracking()
            .Where(m => m.GroupId == groupId
                        && m.UserId == userId
                        && m.IsActive
                        && m.Group.DeletedAt == null)
            .Select(m => m.Role)
            .FirstOrDefaultAsync();

        if (role != GroupRoles.Owner && role != GroupRoles.Admin)
            return Content(string.Empty);

        var request = ViewContext.HttpContext.Request;

        return View(new ViewToggleViewModel
        {
            GroupId = groupId,
            IsMemberView = DashboardViewMode.IsMemberView(request, groupId),
            // Only a GET page can be returned to. After a failed POST there is nothing to go back to.
            ReturnUrl = HttpMethods.IsGet(request.Method)
                ? $"{request.PathBase}{request.Path}{request.QueryString}"
                : null
        });
    }
}
