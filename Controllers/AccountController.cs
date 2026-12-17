using System.Text;
using System.Text.Encodings.Web;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using ClassFundTracker.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace ClassFundTracker.Controllers;

public class AccountController : Controller
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IEmailService _email;
    private readonly PublicUrlOptions _urls;
    private readonly VerificationEmailThrottle _throttle;

    // TempData keys that carry the address and context to the "Check your email" page (never in the URL).
    private const string VerifyEmailKey = "VerifyEmail";
    private const string VerifyReasonKey = "VerifyReason";
    private const string VerifyErrorKey = "VerifyError";

    private const string ResendAnswer =
        "If that address belongs to a Fund-o account that still needs verifying, a new link is on its way. " +
        "Check your inbox and spam folder.";

    public AccountController(UserManager<ApplicationUser> users,
                             SignInManager<ApplicationUser> signIn,
                             IEmailService email,
                             IOptions<PublicUrlOptions> urls,
                             VerificationEmailThrottle throttle)
    {
        _users = users;
        _signIn = signIn;
        _email = email;
        _urls = urls.Value;
        _throttle = throttle;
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
            // Unverified accounts are handled separately: Identity would answer "not allowed" BEFORE checking
            // the password, which would tell anyone that this email has an account.
            if (!await _users.IsEmailConfirmedAsync(user))
                return await UnverifiedLoginAsync(user, model.Password);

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

        // The new account starts unverified (EmailConfirmed = false) and is NOT signed in: the user logs in
        // after following the link. If the email can't be sent now, the next page offers "Resend".
        if (_throttle.TryAcquireForIp(ClientIp()))
            await SendVerificationEmailAsync(user);

        TempData[VerifyEmailKey] = user.Email;
        TempData[VerifyReasonKey] = nameof(VerifyEmailReason.Registered);
        return Ok(new { success = true, redirectUrl = Url.Action(nameof(VerifyEmail)) });
    }

    // ---------- Email verification ----------

    // "Check your email" page with a resend form.
    [HttpGet, AllowAnonymous]
    public IActionResult VerifyEmail()
    {
        Enum.TryParse(TempData[VerifyReasonKey] as string, out VerifyEmailReason reason);

        return View(new VerifyEmailViewModel
        {
            Email = TempData[VerifyEmailKey] as string ?? "",
            Reason = reason,
            Message = TempData["Message"] as string,
            Error = TempData[VerifyErrorKey] as string
        });
    }

    [HttpPost, AllowAnonymous, ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendVerification(ResendVerificationViewModel model)
    {
        if (!ModelState.IsValid)
        {
            TempData[VerifyEmailKey] = model.Email;
            TempData[VerifyErrorKey] = FirstError();
            return RedirectToAction(nameof(VerifyEmail));
        }

        TempData[VerifyEmailKey] = model.Email;

        // The IP limit doesn't depend on the address, so saying so reveals nothing about accounts.
        if (!_throttle.TryAcquireForIp(ClientIp()))
        {
            TempData[VerifyErrorKey] = "Too many requests. Please wait a while before asking for another link.";
            return RedirectToAction(nameof(VerifyEmail));
        }

        var user = await _users.FindByEmailAsync(model.Email);
        if (user is not null && !await _users.IsEmailConfirmedAsync(user))
            await SendVerificationEmailAsync(user);

        // Same answer whether the address is unknown, already verified, throttled or just sent.
        TempData[VerifyReasonKey] = nameof(VerifyEmailReason.Resent);
        TempData["Message"] = ResendAnswer;
        return RedirectToAction(nameof(VerifyEmail));
    }

    // Target of the link in the verification email.
    [HttpGet, AllowAnonymous]
    public async Task<IActionResult> ConfirmEmail(string? userId, string? token)
    {
        var invalid = View(new ConfirmEmailViewModel { Status = ConfirmEmailStatus.Invalid });
        if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token)) return invalid;

        var user = await _users.FindByIdAsync(userId);
        if (user is null) return invalid;   // same page as a bad token: the link alone proves nothing

        string identityToken;
        try
        {
            identityToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(token));
        }
        catch (FormatException)
        {
            return invalid;   // link was truncated or edited
        }

        // Identity validates the token (signature, purpose, user, security stamp, 24-hour lifetime) and only
        // then sets EmailConfirmed. Expired, tampered and unknown links all fail here. An already-verified
        // account with a still-valid link simply succeeds again.
        var result = await _users.ConfirmEmailAsync(user, identityToken);
        return result.Succeeded
            ? View(new ConfirmEmailViewModel { Status = ConfirmEmailStatus.Confirmed })
            : invalid;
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

    // Log-in attempt on an account whose email is not verified yet. The password is checked first, with the
    // same lockout counting as PasswordSignInAsync, so only the account's owner learns that it needs verifying;
    // anyone else gets the usual "Invalid email or password."
    private async Task<IActionResult> UnverifiedLoginAsync(ApplicationUser user, string password)
    {
        const string lockedOut = "Too many attempts. Try again in a few minutes.";
        if (await _users.IsLockedOutAsync(user)) return Fail(lockedOut);

        if (!await _users.CheckPasswordAsync(user, password))
        {
            await _users.AccessFailedAsync(user);
            return await _users.IsLockedOutAsync(user) ? Fail(lockedOut) : Fail("Invalid email or password.");
        }

        await _users.ResetAccessFailedCountAsync(user);

        TempData[VerifyEmailKey] = user.Email;
        TempData[VerifyReasonKey] = nameof(VerifyEmailReason.LoginBlocked);
        return BadRequest(new
        {
            success = false,
            needsVerification = true,
            error = "Please verify your email address before logging in.",
            redirectUrl = Url.Action(nameof(VerifyEmail))
        });
    }

    // Sends a fresh verification link, unless this address was emailed too recently (silently skipped, so the
    // caller's answer never changes). Delivery failures are logged by the email service and swallowed: the
    // "Check your email" page always offers Resend.
    private async Task SendVerificationEmailAsync(ApplicationUser user)
    {
        if (string.IsNullOrEmpty(user.Email) || !_throttle.TryAcquireForEmail(_users.NormalizeEmail(user.Email)))
            return;

        var token = await _users.GenerateEmailConfirmationTokenAsync(user);
        // Base64Url so the token survives email clients that mangle '+', '/' and '='.
        var encoded = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
        var link = PublicLink(Url.Action(nameof(ConfirmEmail), "Account", new { userId = user.Id, token = encoded })!);
        var name = string.IsNullOrWhiteSpace(user.FullName) ? "there" : user.FullName;

        try
        {
            await _email.SendAsync(user.Email, "Verify your Fund-o email address",
                $"<p>Hi {HtmlEncoder.Default.Encode(name)},</p>" +
                "<p>Thanks for signing up for Fund-o. Confirm that this is your email address to activate your account. " +
                "The link expires in 24 hours.</p>" +
                $"<p><a href=\"{HtmlEncoder.Default.Encode(link)}\">Verify my email</a></p>" +
                "<p>If you didn't create a Fund-o account, you can ignore this email.</p>");
        }
        catch (EmailDeliveryException)
        {
            // Already logged by the email service (without the link or any credentials).
        }
    }

    private string? ClientIp() => HttpContext.Connection.RemoteIpAddress?.ToString();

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
