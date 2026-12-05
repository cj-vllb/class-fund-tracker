using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClassFundTracker.ViewComponents;

// The top-right unit used by every layout: the notification bell (unread count + dropdown) and the
// avatar button + dropdown (Edit Profile / Log Out). It replaces the old static profile icon.
// Use it in a layout with:  @await Component.InvokeAsync("ProfileMenu")
public class ProfileMenuViewComponent : ViewComponent
{
    private const int DropdownCount = 6;

    private readonly UserManager<ApplicationUser> _users;
    private readonly NotificationService _notifications;

    public ProfileMenuViewComponent(UserManager<ApplicationUser> users, NotificationService notifications)
    {
        _users = users;
        _notifications = notifications;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (UserClaimsPrincipal.Identity?.IsAuthenticated != true)
            return Content(string.Empty);

        var user = await _users.GetUserAsync(UserClaimsPrincipal);
        if (user is null)
            return Content(string.Empty);

        // Only this user's notifications (the user id comes from Identity, never from the browser).
        var visible = _notifications.VisibleTo(user.Id).AsNoTracking();

        var unreadCount = await visible.CountAsync(n => !n.IsRead);

        var recent = await visible
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.NotificationId)
            .Take(DropdownCount)
            .Select(n => new NotificationItemViewModel
            {
                NotificationId = n.NotificationId,
                Title = n.Title,
                Message = n.Message,
                IsRead = n.IsRead,
                CreatedAt = n.CreatedAt
            })
            .ToListAsync();

        var request = ViewContext.HttpContext.Request;

        return View(new ProfileMenuViewModel
        {
            FullName = user.FullName,
            ImageUrl = string.IsNullOrEmpty(user.ProfileImagePath) ? null : Url.Content("~/" + user.ProfileImagePath),
            UnreadCount = unreadCount,
            RecentNotifications = recent,
            // Only a GET page can be returned to. After a POST there is nothing to go back to.
            ReturnUrl = HttpMethods.IsGet(request.Method)
                ? $"{request.PathBase}{request.Path}{request.QueryString}"
                : null
        });
    }
}
