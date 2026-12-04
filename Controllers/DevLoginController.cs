using ClassFundTracker.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace ClassFundTracker.Controllers;

// TEMPORARY - for local preview only. DELETE before committing.
public class DevLoginController : Controller
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IWebHostEnvironment _env;

    public DevLoginController(UserManager<ApplicationUser> users,
        SignInManager<ApplicationUser> signIn, IWebHostEnvironment env)
    {
        _users = users; _signIn = signIn; _env = env;
    }

    // Visit /DevLogin (or /DevLogin?name=Anna&email=anna@test.com for a second user)
    public async Task<IActionResult> Index(string name = "Test User", string email = "test@classfund.local")
    {
        if (!_env.IsDevelopment()) return NotFound();

        var user = await _users.FindByEmailAsync(email);
        if (user == null)
        {
            user = new ApplicationUser { UserName = email, Email = email, FullName = name };
            var result = await _users.CreateAsync(user, "Test@1234");
            if (!result.Succeeded) return Content(string.Join(", ", result.Errors.Select(e => e.Description)));
        }

        await _signIn.SignInAsync(user, isPersistent: false);
        return Redirect("/Group");
    }
}