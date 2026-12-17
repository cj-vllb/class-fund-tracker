using ClassFundTracker.Data;
using ClassFundTracker.Models;
using ClassFundTracker.Services;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

// Cloudflare Tunnel testing (launch profile "tunnel"). The app stays in Development (user secrets, no
// Production-only startup requirements) but is reachable from the internet through cloudflared, so it gets
// production-style protections: no detailed error pages, Secure auth cookie, and the original HTTPS scheme
// taken from X-Forwarded-Proto. Off for the normal "http"/"https" profiles.
var behindTunnel = builder.Configuration.GetValue<bool>("CloudflareTunnel:Enabled");

if (behindTunnel)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;

        // Trust forwarded headers ONLY from this machine (cloudflared connects to localhost).
        // Headers sent by anyone else are ignored.
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse("127.0.0.0/8"));
        options.KnownProxies.Add(System.Net.IPAddress.IPv6Loopback);
    });

    // A visitor who used http:// on the tunnel address is sent to https:// (Cloudflare serves it on 443).
    builder.Services.AddHttpsRedirection(options => options.HttpsPort = 443);

    // In Development ASP.NET Core always adds the developer exception page as the OUTERMOST middleware.
    // UseExceptionHandler below catches normal errors, but when the error page itself fails (e.g. the database
    // is down for a signed-in user) the exception reaches that page, which would show stack traces and SQL
    // errors to tunnel visitors. This filter replaces its output with a generic page. Details stay in the log.
    builder.Services.AddSingleton<IDeveloperPageExceptionFilter, GenericDeveloperPageFilter>();
}

builder.Services.AddControllersWithViews();

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    // Password requirements
    options.Password.RequiredLength = 8;
    options.Password.RequireLowercase = true;
    options.Password.RequireUppercase = true;
    options.Password.RequireDigit = true;
    options.Password.RequireNonAlphanumeric = true;   // at least one special character

    // User requirements
    options.User.RequireUniqueEmail = true;

    // Account lockout
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);

    // Email verification: nobody can sign in until they followed the link sent to their address
    // (AccountController.ConfirmEmail sets EmailConfirmed). Verification links use their own 24-hour token provider.
    options.SignIn.RequireConfirmedEmail = true;
    options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProviderOptions.ProviderName;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddPasswordValidator<NoSpacePasswordValidator>()   // server-side: no spaces in passwords
.AddDefaultTokenProviders()
.AddTokenProvider<EmailConfirmationTokenProvider<ApplicationUser>>(EmailConfirmationTokenProviderOptions.ProviderName);

// Limits how often verification emails can be sent (per address and per IP).
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<VerificationEmailThrottle>();

// Password reset token expiration
builder.Services.Configure<DataProtectionTokenProviderOptions>(options =>
    options.TokenLifespan = TimeSpan.FromHours(2));

// Authentication cookie settings
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Auth";
    options.AccessDeniedPath = "/Account/Auth";
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
    options.Cookie.HttpOnly = true;

    // Development: allow HTTP and HTTPS for local network testing.
    // Production and Cloudflare Tunnel testing: always require HTTPS.
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment() && !behindTunnel
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

// Email service: Gmail SMTP when the Smtp settings are present (required outside Development),
// plus the trusted public URL used in email links. See Services/EmailServiceSetup.cs.
builder.Services.AddFundoEmail(builder.Configuration, builder.Environment);

// Profile feature: saves/validates/deletes profile pictures.
builder.Services.AddScoped<IProfileImageService, ProfileImageService>();

// Notifications: creates notification rows inside the action that causes them.
builder.Services.AddScoped<NotificationService>();

// Trash: permanently removes groups that have been in Trash for 30+ days (and hold no financial records).
builder.Services.AddHostedService<TrashCleanupService>();

var app = builder.Build();

if (behindTunnel)
{
    // First in the pipeline: everything after it (redirects, cookies, authentication) sees the visitor's
    // real scheme (https) and IP instead of cloudflared's local http connection.
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment() || behindTunnel)
{
    // Generic error page; never stack traces to visitors.
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

if (!app.Environment.IsDevelopment())
{
    // HTTPS redirection remains enabled outside Development.
    app.UseHttpsRedirection();
}
else if (behindTunnel)
{
    // Only requests that really came through the tunnel (UseForwardedHeaders applied a trusted X-Forwarded-Proto
    // and recorded X-Original-Proto) are redirected. Direct http://localhost requests are left alone, and a
    // tunnel request without the header can never loop.
    app.UseWhen(context => context.Request.Headers.ContainsKey("X-Original-Proto"),
        branch => branch.UseHttpsRedirection());
}

// Profile pictures are uploaded while the app is running. MapStaticAssets() below only knows
// the files that existed at build time, so /uploads gets its own static-file middleware.
var uploadsRoot = Path.Combine(app.Environment.WebRootPath, "uploads");
Directory.CreateDirectory(uploadsRoot);

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(uploadsRoot),
    RequestPath = "/uploads",
    OnPrepareResponse = context =>
        context.Context.Response.Headers["X-Content-Type-Options"] = "nosniff"
});

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.Run();

// Cloudflare Tunnel mode only (registered above): the developer exception page shows this instead of the
// exception. It never calls next, so no exception details, stack traces or SQL errors reach the browser.
sealed class GenericDeveloperPageFilter : IDeveloperPageExceptionFilter
{
    public async Task HandleExceptionAsync(ErrorContext errorContext, Func<ErrorContext, Task> next)
    {
        var response = errorContext.HttpContext.Response;
        if (response.HasStarted)
        {
            return;
        }

        response.Clear();
        response.StatusCode = StatusCodes.Status500InternalServerError;
        response.ContentType = "text/html; charset=utf-8";
        response.Headers.CacheControl = "no-store";
        await response.WriteAsync(
            "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Error - Fund-o</title></head>" +
            "<body><h1>Something went wrong</h1><p>Please go back and try again in a moment.</p></body></html>");
    }
}