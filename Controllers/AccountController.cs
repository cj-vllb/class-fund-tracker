using System.Text.Encodings.Web;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace ClassFundTracker.Controllers;

public class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IEmailService _email;
    private readonly PublicUrlOptions _urls;

    public AccountController(UserManager<ApplicationUser> users,
                             SignInManager<ApplicationUser> signIn,
                             IEmailService email,
                             IOptions<PublicUrlOptions> urls)
    {
        _users = users;
        _signIn = signIn;
        _email = email;
        _urls = urls.Value;
    }

    // ---------- Choice page: Get Started -> Log in / Register ----------
    // Navigation only. It is shown to everyone (also signed-in users) so the transition flow is the
    // same every time; Auth below still redirects a signed-in user away from the login form.
    [HttpGet, AllowAnonymous]
    public IActionResult Start() => View();

    // ---------- Page ----------
    [HttpGet, AllowAnonymous]
    public IActionResult Auth(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
            return LocalRedirect(SafeUrl(returnUrl));

        ViewData["ReturnUrl"] = returnUrl;
        return View();
    }

    // ---------- Log in ----------
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid) return Fail(FirstError());

        var user = await _users.FindByEmailAsync(model.Email);
        if (user is not null)
        {
            // lockoutOnFailure: repeated bad passwords lock the account temporarily
            var result = await _signIn.PasswordSignInAsync(user, model.Password, model.RememberMe, lockoutOnFailure: true);
            if (result.Succeeded) return Ok(new { success = true, redirectUrl = SafeUrl(model.ReturnUrl) });
            if (result.IsLockedOut) return Fail("Too many attempts. Try again in a few minutes.");
        }

        // Same message whether the email or the password was wrong, so accounts can't be guessed.
        return Fail("Invalid email or password.");
    }

    // ---------- Sign up ----------
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        if (!ModelState.IsValid) return Fail(FirstError());

        var user = new ApplicationUser
        {
            UserName = model.Email,
            Email = model.Email,
            FullName = model.Name.Trim()
        };

        var result = await _users.CreateAsync(user, model.Password); // password is hashed by Identity
        if (!result.Succeeded)
            return Fail(string.Join(" ", result.Errors.Select(e => e.Description)));

        await _signIn.SignInAsync(user, isPersistent: false);
        return Ok(new { success = true, redirectUrl = SafeUrl(model.ReturnUrl) });
    }

    // ---------- Log out ----------
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signIn.SignOutAsync();
        return RedirectToAction(nameof(Auth));
    }

    // ---------- Forgot password ----------
    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid) return Fail("Enter a valid email.");

        var user = await _users.FindByEmailAsync(model.Email);
        if (user is not null)
        {
            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var link = PublicLink(Url.Action(nameof(ResetPassword), "Account", new { email = user.Email, token })!);

            try
            {
                await _email.SendAsync(user.Email!, "Reset your Fund-o password",
                    $"<p>Use the link below to choose a new password. It expires in 2 hours.</p>" +
                    $"<p><a href=\"{HtmlEncoder.Default.Encode(link)}\">Reset password</a></p>");
            }
            catch (EmailDeliveryException)
            {
                // Already logged by the email service (without the link or any credentials).
                // The answer below stays the same, so it never reveals whether the account exists.
            }
        }

        // Always the same answer, whether or not the email exists.
        return Ok(new { success = true });
    }

    [HttpGet, AllowAnonymous]
    public IActionResult ResetPassword(string? email, string? token)
    {
        if (string.IsNullOrEmpty(email) || string.IsNullOrEmpty(token))
            return RedirectToAction(nameof(Auth));

        return View(new ResetPasswordViewModel { Email = email, Token = token });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (!ModelState.IsValid) return View(model);

        var user = await _users.FindByEmailAsync(model.Email);
        if (user is not null)
        {
            var result = await _users.ResetPasswordAsync(user, model.Token, model.Password);
            if (!result.Succeeded)
            {
                foreach (var e in result.Errors) ModelState.AddModelError("", e.Description);
                return View(model);
            }
        }

        TempData["Message"] = "Password updated. You can log in now.";
        return RedirectToAction(nameof(Auth));
    }

    // ---------- Helpers ----------
    private IActionResult Fail(string error) => BadRequest(new { success = false, error });

    private string FirstError() =>
        ModelState.Values.SelectMany(v => v.Errors).Select(e => e.ErrorMessage)
                  .FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? "Check your details and try again.";

    // Absolute link for an email. Built from the configured App:PublicBaseUrl, never from the request's
    // Host header (which a client can forge). Outside Development that setting is required at startup;
    // the request address is only a fallback for local testing.
    private string PublicLink(string relativePath)
    {
        var baseUrl = string.IsNullOrWhiteSpace(_urls.PublicBaseUrl)
            ? $"{Request.Scheme}://{Request.Host}"
            : _urls.PublicBaseUrl;

        return baseUrl.TrimEnd('/') + relativePath;
    }

    // Only redirect to URLs on this site (prevents open-redirect attacks)
    private string SafeUrl(string? url) =>
        !string.IsNullOrEmpty(url) && Url.IsLocalUrl(url) ? url : Url.Action("Index", "Group")!;
}
