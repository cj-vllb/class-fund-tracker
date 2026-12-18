using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClassFundTracker.Models;
using ClassFundTracker.Tests.Infrastructure;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClassFundTracker.Tests.Web;

// TC20 User Authentication and Login (real HTTP pipeline, SQL Server LocalDB).
// The application is hosted in memory by FundoWebApplicationFactory and driven like a browser: GET the page,
// take its antiforgery token, POST the form, keep the cookies. Routes: GET /Account/Auth (login page),
// POST /Account/Login (JSON answer + Identity cookie), POST /Account/Logout, protected page GET /Group
// ([Authorize]; anonymous visitors are redirected to /Account/Auth?ReturnUrl=%2FGroup).
[TestFixture]
public class AuthenticationTests
{
    private const string IdentityCookie = ".AspNetCore.Identity.Application";
    private const string LoginRedirect = "/Account/Auth?ReturnUrl=%2FGroup";
    private static readonly Regex InputTag = new("<input[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex ValueAttribute = new("value=\"([^\"]*)\"", RegexOptions.IgnoreCase);

    private SqlServerTestDatabase? _db;
    private FundoWebApplicationFactory? _app;

    [SetUp]
    public void SetUp()
    {
        _db = SqlServerTestDatabase.Create();
        _app = new FundoWebApplicationFactory(_db);
    }

    // Runs after a failed step too: the hosted app is stopped first (releasing its connections), then the
    // temporary database is dropped, even if stopping the app throws.
    [TearDown]
    public async Task TearDown()
    {
        try
        {
            if (_app != null)
            {
                await _app.DisposeAsync();
            }
        }
        finally
        {
            _db?.Dispose();
        }
    }

    // Where a redirect points, as a local path and query ("/Account/Auth?..."), whether absolute or relative.
    private static string? RedirectTarget(HttpResponseMessage response)
    {
        var location = response.Headers.Location;
        if (location == null)
        {
            return null;
        }

        return location.IsAbsoluteUri ? location.PathAndQuery : location.OriginalString;
    }

    private static string? IdentitySetCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.FirstOrDefault(c => c.StartsWith(IdentityCookie + "=", StringComparison.Ordinal))
            : null;

    // The antiforgery token of the first form on the page (the same hidden field a browser would submit).
    private static async Task<string> AntiforgeryTokenFromAsync(HttpClient client, string path)
    {
        using var page = await client.GetAsync(path);
        Assert.That(page.StatusCode, Is.EqualTo(HttpStatusCode.OK), $"Setup: {path} opens to read its antiforgery token");

        var html = await page.Content.ReadAsStringAsync();
        var token = InputTag.Matches(html)
            .Select(m => m.Value)
            .Where(tag => tag.Contains("name=\"__RequestVerificationToken\"", StringComparison.OrdinalIgnoreCase))
            .Select(tag => ValueAttribute.Match(tag).Groups[1].Value)
            .FirstOrDefault(v => v.Length > 0);

        Assert.That(token, Is.Not.Null, $"Setup: {path} contains an antiforgery token");
        return token!;
    }

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password)
    {
        var token = await AntiforgeryTokenFromAsync(client, "/Account/Auth");
        return await client.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = password,
            ["RememberMe"] = "false",
            ["ReturnUrl"] = "",
            ["__RequestVerificationToken"] = token
        }));
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    [Test]
    public async Task TC20_UserAuthenticationAndLogin()
    {
        // Arrange: a verified account created through the application's own UserManager (real password hashing
        // and password rules), and a browser-like client: cookies kept, redirects NOT followed so they can be
        // checked, https because the Identity cookie is Secure outside Development.
        var app = _app!;
        const string fullName = "Tina Tester";
        const string password = "Valid#Pass123";
        var email = $"{Guid.NewGuid():N}@example.test";
        string userId;

        using (var scope = app.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = email, Email = email, FullName = fullName, EmailConfirmed = true };
            var created = await users.CreateAsync(user, password);
            Assert.That(created.Succeeded, Is.True,
                "Arrange: test account created (" + string.Join(" ", created.Errors.Select(e => e.Description)) + ")");
            userId = user.Id;
        }

        using var client = app.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri("https://localhost")
        });

        using (var anonymous = await client.GetAsync("/Group"))
        {
            Assert.That(anonymous.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), "Arrange (precondition): /Group is protected before login");
            Assert.That(RedirectTarget(anonymous), Is.EqualTo(LoginRedirect), "Arrange (precondition): anonymous visitor sent to the login page");
        }

        // ---------- Step 1: login with valid credentials ----------
        // Step 1 - Act
        using var login = await PostLoginAsync(client, email, password);

        // Step 1 - Assert
        var loginJson = await JsonOf(login);
        var loginCookie = IdentitySetCookie(login);
        Assert.Multiple(() =>
        {
            Assert.That(login.StatusCode, Is.EqualTo(HttpStatusCode.OK), "Step 1: valid credentials accepted");
            Assert.That(loginJson.GetProperty("success").GetBoolean(), Is.True, "Step 1: success = true");
            Assert.That(loginJson.GetProperty("redirectUrl").GetString(), Is.EqualTo("/Group"), "Step 1: the page sends the user to their groups");
            Assert.That(loginCookie, Is.Not.Null, "Step 1: authentication cookie issued");
            Assert.That(loginCookie, Does.Contain("httponly").IgnoreCase, "Step 1: cookie is HttpOnly");
            Assert.That(loginCookie, Does.Contain("secure").IgnoreCase, "Step 1: cookie is Secure");
            Assert.That(loginCookie, Does.Contain("samesite=lax").IgnoreCase, "Step 1: cookie is SameSite=Lax");
        });

        // ---------- Step 2: the authenticated page is accessible ----------
        // Step 2 - Act
        using var groups = await client.GetAsync("/Group");
        var groupsHtml = await groups.Content.ReadAsStringAsync();

        // Step 2 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(groups.StatusCode, Is.EqualTo(HttpStatusCode.OK), "Step 2: /Group opens after login");
            Assert.That(groupsHtml, Does.Contain(fullName), "Step 2: the page belongs to the signed-in user (name in the profile menu)");
            Assert.That(groupsHtml, Does.Contain("action=\"/Account/Logout\""), "Step 2: the page offers Log Out");
        });

        // ---------- Step 3: logout ends the session ----------
        // Step 3 - Arrange: the signed-in page's token (a token from the anonymous login page is not valid now).
        var logoutToken = await AntiforgeryTokenFromAsync(client, "/Group");

        // Step 3 - Act
        using var logout = await client.PostAsync("/Account/Logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = logoutToken
        }));

        // Step 3 - Assert
        var logoutCookie = IdentitySetCookie(logout);
        Assert.Multiple(() =>
        {
            Assert.That(logout.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), "Step 3: logout accepted");
            Assert.That(RedirectTarget(logout), Is.EqualTo("/Account/Auth"), "Step 3: sent back to the login page");
            Assert.That(logoutCookie, Is.Not.Null, "Step 3: the authentication cookie is cleared");
            Assert.That(logoutCookie, Does.Contain("expires=Thu, 01 Jan 1970").IgnoreCase, "Step 3: cleared cookie is expired");
        });

        // ---------- Step 4: the protected page is no longer accessible ----------
        // Step 4 - Act
        using var afterLogout = await client.GetAsync("/Group");

        // Step 4 - Assert
        Assert.Multiple(() =>
        {
            Assert.That(afterLogout.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), "Step 4: /Group refused after logout");
            Assert.That(RedirectTarget(afterLogout), Is.EqualTo(LoginRedirect), "Step 4: redirected to the login page");
        });

        // ---------- Step 5: login with an incorrect password is rejected ----------
        // Step 5 - Act
        using var wrongLogin = await PostLoginAsync(client, email, "Wrong#Pass456");
        var wrongJson = await JsonOf(wrongLogin);
        using var afterWrong = await client.GetAsync("/Group");

        // Step 5 - Assert
        ApplicationUser stored;
        using (var db = _db!.CreateContext())
        {
            stored = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        }

        Assert.Multiple(() =>
        {
            Assert.That(wrongLogin.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest), "Step 5: incorrect password rejected");
            Assert.That(wrongJson.GetProperty("success").GetBoolean(), Is.False, "Step 5: success = false");
            Assert.That(wrongJson.GetProperty("error").GetString(), Is.EqualTo("Invalid email or password."),
                "Step 5: generic message that does not reveal which part was wrong");
            Assert.That(IdentitySetCookie(wrongLogin), Is.Null, "Step 5: no authentication cookie issued");
            Assert.That(afterWrong.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), "Step 5: /Group still refused");
            Assert.That(RedirectTarget(afterWrong), Is.EqualTo(LoginRedirect), "Step 5: still redirected to the login page");
            Assert.That(stored.AccessFailedCount, Is.EqualTo(1), "Step 5: the failed attempt is counted toward lockout");
            Assert.That(stored.LockoutEnd, Is.Null, "Step 5: one wrong password does not lock the account");
            Assert.That(app.Emails.Count, Is.Zero, "Whole flow: no email was sent");
        });
    }
}
