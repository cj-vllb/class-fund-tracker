using ClassFundTracker.Models;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace ClassFundTracker.ViewComponents;

// The avatar button + dropdown (Edit Profile / Log Out) in the top-right corner of the
// Group Management layout. It replaces the old static profile icon.
// Use it in a layout with:  @await Component.InvokeAsync("ProfileMenu")
public class ProfileMenuViewComponent : ViewComponent
{
    private readonly UserManager<ApplicationUser> _users;

    public ProfileMenuViewComponent(UserManager<ApplicationUser> users) => _users = users;

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (UserClaimsPrincipal.Identity?.IsAuthenticated != true)
            return Content(string.Empty);

        var user = await _users.GetUserAsync(UserClaimsPrincipal);
        if (user is null)
            return Content(string.Empty);

        return View(new ProfileMenuViewModel
        {
            FullName = user.FullName,
            ImageUrl = string.IsNullOrEmpty(user.ProfileImagePath) ? null : Url.Content("~/" + user.ProfileImagePath)
        });
    }
}
