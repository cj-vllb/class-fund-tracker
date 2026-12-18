using System.Security.Claims;
using ClassFundTracker.Controllers;
using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace ClassFundTracker.Tests.Infrastructure;

// Builds a real controller as one request from one signed-in user would get it: its own DbContext on the test
// database, a real UserManager over that context, the real NotificationService, and a request carrying only
// the claims and cookies given here. Create a new controller for every request, like ASP.NET Core does.
//
// Not covered here (a controller called directly skips the MVC pipeline): [Authorize], antiforgery validation
// and model binding/[Required] validation. Tests therefore always send complete forms.
public static class TestControllers
{
    public static DashboardController Dashboard(TestDatabase database, ApplicationUser user,
        IReadOnlyDictionary<string, string>? cookies = null) =>
        Dashboard(database.CreateContext, user, cookies);

    public static GroupController Group(TestDatabase database, ApplicationUser user) =>
        Group(database.CreateContext, user);

    // Same controllers on any database (for example SqlServerTestDatabase.CreateContext): every call gets a NEW
    // context, so controllers used in parallel never share a context or a connection.
    public static DashboardController Dashboard(Func<ApplicationDbContext> createContext, ApplicationUser user,
        IReadOnlyDictionary<string, string>? cookies = null)
    {
        var db = createContext();
        var controller = new DashboardController(
            db, CreateUserManager(db), UnusedContentRoot(), new NotificationService(db), NullLogger<DashboardController>.Instance);
        return SignIn(controller, user, cookies);
    }

    public static GroupController Group(Func<ApplicationDbContext> createContext, ApplicationUser user)
    {
        var db = createContext();
        var controller = new GroupController(
            db, CreateUserManager(db), new NotificationService(db), UnusedContentRoot(), NullLogger<GroupController>.Instance);
        return SignIn(controller, user, cookies: null);
    }

    private static UserManager<ApplicationUser> CreateUserManager(ApplicationDbContext db) =>
        new UserManager<ApplicationUser>(
            new UserStore<ApplicationUser>(db),
            Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            new ServiceCollection().BuildServiceProvider(),
            NullLogger<UserManager<ApplicationUser>>.Instance);

    // Proof uploads are not exercised; the content root points at a folder that is never written.
    private static IWebHostEnvironment UnusedContentRoot() =>
        Mock.Of<IWebHostEnvironment>(e =>
            e.ContentRootPath == Path.Combine(Path.GetTempPath(), "fundo-tests-unused-content-root"));

    private static T SignIn<T>(T controller, ApplicationUser user, IReadOnlyDictionary<string, string>? cookies)
        where T : Controller
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(ClaimTypes.Name, user.UserName!) },
                authenticationType: "Test")),
            RequestServices = new ServiceCollection().BuildServiceProvider()
        };

        if (cookies != null && cookies.Count > 0)
        {
            http.Request.Headers.Cookie = string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}"));
        }

        controller.ControllerContext = new ControllerContext { HttpContext = http };
        controller.TempData = new TempDataDictionary(http, Mock.Of<ITempDataProvider>());
        controller.Url = Mock.Of<IUrlHelper>();   // notification links become null, which the model allows
        return controller;
    }
}
