using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace ClassFundTracker.Controllers;

[Authorize]
[AutoValidateAntiforgeryToken]
public class ProfileController : Controller
{
    // 2 MB image + room for the other form fields.
    private const int MaxRequestBytes = 3 * 1024 * 1024;

    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IProfileImageService _images;

    public ProfileController(UserManager<ApplicationUser> users,
                             SignInManager<ApplicationUser> signIn,
                             IProfileImageService images)
    {
        _users = users;
        _signIn = signIn;
        _images = images;
    }

    // ---------- Page ----------
    [HttpGet]
    public async Task<IActionResult> Edit(string? returnUrl = null)
    {
        // Always the signed-in user from the cookie: nobody can open another user's profile.
        var user = await _users.GetUserAsync(User);
        if (user is null)
        {
            // The cookie belongs to an account that no longer exists. Sign out and let the
            // app's own login redirect (the cookie LoginPath) take over.
            await _signIn.SignOutAsync();
            return Challenge();
        }

        return View(new EditProfileViewModel
        {
            Email = user.Email,
            FullName = user.FullName,
            Section = user.Section,
            Nickname = user.Nickname,
            ShortDescription = user.ShortDescription,
            PositionDescription = user.PositionDescription,
            BackUrl = ResolveBackUrl(returnUrl),
            CurrentProfileImageUrl = ImageUrl(user.ProfileImagePath)
        });
    }

    // Back button target. Only local URLs are accepted (no open redirect). Order: the explicit
    // returnUrl, then the page the user came from (Referer, same site only), then the group list.
    // A return URL that points back at the profile page itself is ignored.
    private string ResolveBackUrl(string? returnUrl)
    {
        bool Usable(string? url) =>
            !string.IsNullOrWhiteSpace(url) && Url.IsLocalUrl(url) &&
            !url!.StartsWith("/Profile", StringComparison.OrdinalIgnoreCase);

        if (Usable(returnUrl)) return returnUrl!;

        var referer = Request.Headers.Referer.ToString();
        if (Uri.TryCreate(referer, UriKind.Absolute, out var uri) &&
            string.Equals(uri.Host, Request.Host.Host, StringComparison.OrdinalIgnoreCase))
        {
            var local = uri.PathAndQuery;
            if (Usable(local)) return local;
        }

        return Url.Action("Index", "Group")!;
    }

    // ---------- Save (called with fetch, answers with JSON like AccountController) ----------
    [HttpPost]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Edit(EditProfileViewModel model)
    {
        var user = await _users.GetUserAsync(User);
        if (user is null)
        {
            return Unauthorized(new
            {
                success = false,
                error = "Please log in again.",
                redirectUrl = Url.Action("Auth", "Account")
            });
        }

        // field name -> message. The page shows each one under its own input.
        var errors = new Dictionary<string, string>();

        // 1. Name / Section rules (from the view model attributes)
        foreach (var pair in ModelState)
        {
            if (pair.Value is { Errors.Count: > 0 } entry && !string.IsNullOrEmpty(pair.Key))
                errors[pair.Key] = entry.Errors[0].ErrorMessage;
        }

        // 2. Image rules (size, type, real file signature)
        var hasNewImage = model.ProfileImage is { Length: > 0 };
        if (hasNewImage)
        {
            var imageError = _images.Validate(model.ProfileImage!);
            if (imageError is not null) errors["ProfileImage"] = imageError;
        }

        // 3. Password rules. Only checked when the person typed a new password.
        var current = model.CurrentPassword ?? string.Empty;
        var newPassword = model.NewPassword ?? string.Empty;
        var confirm = model.ConfirmPassword ?? string.Empty;
        var changingPassword = newPassword.Length > 0 || confirm.Length > 0;

        if (changingPassword)
        {
            if (newPassword.Length == 0)
                errors["NewPassword"] = "Enter your new password.";

            if (confirm.Length == 0)
                errors["ConfirmPassword"] = "Confirm your new password.";
            else if (newPassword != confirm)
                errors["ConfirmPassword"] = "Passwords do not match.";

            if (current.Length == 0)
            {
                errors["CurrentPassword"] = "Enter your current password.";
            }
            else if (!await _users.CheckPasswordAsync(user, current))
            {
                // ChangePasswordAsync does not count toward lockout, so we count it here.
                // This stops someone on an unlocked computer from guessing the current password.
                await _users.AccessFailedAsync(user);
                if (await _users.IsLockedOutAsync(user))
                {
                    await _signIn.SignOutAsync();
                    return StatusCode(StatusCodes.Status423Locked, new
                    {
                        success = false,
                        error = "Too many wrong passwords. You were logged out. Try again in a few minutes.",
                        redirectUrl = Url.Action("Auth", "Account")
                    });
                }
                errors["CurrentPassword"] = "Current password is incorrect.";
            }
            else
            {
                await _users.ResetAccessFailedCountAsync(user);
                if (newPassword.Length > 0 && newPassword == current)
                    errors["NewPassword"] = "New password must be different from the current one.";
            }

            // Run Identity's rules (length, upper/lower case, digit) before saving anything.
            if (newPassword.Length > 0 && !errors.ContainsKey("NewPassword"))
            {
                var problems = new List<string>();
                foreach (var validator in _users.PasswordValidators)
                {
                    var check = await validator.ValidateAsync(_users, user, newPassword);
                    if (!check.Succeeded) problems.AddRange(check.Errors.Select(e => e.Description));
                }
                if (problems.Count > 0) errors["NewPassword"] = string.Join(" ", problems);
            }
        }

        if (errors.Count > 0)
            return BadRequest(new { success = false, error = errors.Values.First(), errors });

        // ---------- Everything is valid: save ----------
        var oldImagePath = user.ProfileImagePath;
        string? newImagePath = null;

        user.FullName = model.FullName.Trim();
        user.Section = string.IsNullOrWhiteSpace(model.Section) ? null : model.Section.Trim();
        user.Nickname = string.IsNullOrWhiteSpace(model.Nickname) ? null : model.Nickname.Trim();
        user.ShortDescription = string.IsNullOrWhiteSpace(model.ShortDescription) ? null : model.ShortDescription.Trim();
        // Descriptive text only. It is never used for authorization or Identity roles.
        user.PositionDescription = string.IsNullOrWhiteSpace(model.PositionDescription) ? null : model.PositionDescription.Trim();

        if (hasNewImage)
        {
            try
            {
                newImagePath = await _images.SaveAsync(model.ProfileImage!, user.Id);
                user.ProfileImagePath = newImagePath;
            }
            catch (IOException)
            {
                return StatusCode(500, new { success = false, error = "Could not save the image. Try again." });
            }
        }

        var update = await _users.UpdateAsync(user);
        if (!update.Succeeded)
        {
            if (newImagePath is not null) _images.Delete(user.Id, newImagePath);
            return BadRequest(new
            {
                success = false,
                error = string.Join(" ", update.Errors.Select(e => e.Description))
            });
        }

        if (newImagePath is not null) _images.Delete(user.Id, oldImagePath);

        if (changingPassword)
        {
            var result = await _users.ChangePasswordAsync(user, current, newPassword);
            if (!result.Succeeded)
            {
                var message = string.Join(" ", result.Errors.Select(e => e.Description));
                return BadRequest(new
                {
                    success = false,
                    error = message,
                    errors = new Dictionary<string, string> { ["NewPassword"] = message }
                });
            }

            // The password was changed successfully: sign the user out (this only runs after
            // ChangePasswordAsync succeeded) and send them to the Login page, where the message
            // below is shown. They must log in again with the new password.
            await _signIn.SignOutAsync();
            TempData["Message"] = "Your password was changed successfully. Please sign in again with your new password.";

            return Ok(new
            {
                success = true,
                passwordChanged = true,
                message = "Password changed. Redirecting to the login page…",
                redirectUrl = Url.Action("Auth", "Account")
            });
        }

        return Ok(new
        {
            success = true,
            message = "Profile updated.",
            fullName = user.FullName,
            section = user.Section,
            imageUrl = ImageUrl(user.ProfileImagePath)
        });
    }

    private string? ImageUrl(string? path) =>
        string.IsNullOrEmpty(path) ? null : Url.Content("~/" + path);
}
