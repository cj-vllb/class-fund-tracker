using ClassFundTracker.Controllers;
using ClassFundTracker.Data;
using ClassFundTracker.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ClassFundTracker.Tests.Infrastructure;

// Hosts the real Fund-o application in memory (the whole HTTP pipeline: routing, authentication cookie,
// [Authorize], antiforgery, model binding, Razor views) against ONE temporary LocalDB database.
//
// Isolation, without touching application code:
//   - Environment "Testing" (not Development), so ASP.NET Core never loads the app's user-secrets.
//   - Every configuration source the app loaded by default (appsettings.json with DefaultConnection, environment
//     variables, command line) is removed before Program.cs reads configuration; only the in-memory values below
//     exist. The Smtp values are placeholders that only satisfy the startup check outside Development.
//   - The app's DbContext registration is replaced by the given SqlServerTestDatabase connection string.
//   - IEmailService is replaced by a recorder, so nothing can ever be sent (no SMTP connection is made).
//   - Data Protection uses in-memory keys, so the machine's key ring (%LOCALAPPDATA%\ASP.NET\DataProtection-Keys,
//     shared with the development app) is never read or written.
//   - TrashCleanupService (background purge) is not started.
//
// WebApplicationFactory<HomeController>: any public type of the app assembly identifies its entry point, so the
// app needs no "public partial class Program".
public sealed class FundoWebApplicationFactory : WebApplicationFactory<HomeController>
{
    private readonly string _connectionString;

    public FundoWebApplicationFactory(SqlServerTestDatabase database) => _connectionString = database.ConnectionString;

    // Emails the application tried to send (none are delivered).
    public RecordingEmailService Emails { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.Sources.Clear();
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CloudflareTunnel:Enabled"] = "false",
                ["Smtp:SenderEmail"] = "no-reply@example.test",
                ["Smtp:Username"] = "placeholder-user",
                ["Smtp:Password"] = "placeholder-not-a-secret",
                ["App:PublicBaseUrl"] = "https://localhost",
                ["Logging:LogLevel:Default"] = "Warning"
            });
        });

        builder.ConfigureServices(services =>
        {
            // The app's SQL Server registration (DefaultConnection) is removed completely, then replaced.
            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.AddDbContext<ApplicationDbContext>(options => options.UseSqlServer(_connectionString));

            services.RemoveAll<IEmailService>();
            services.AddSingleton<IEmailService>(Emails);

            services.AddDataProtection().UseEphemeralDataProtectionProvider();

            foreach (var cleanup in services
                         .Where(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(TrashCleanupService))
                         .ToList())
            {
                services.Remove(cleanup);
            }
        });
    }

    public sealed class RecordingEmailService : IEmailService
    {
        private int _count;

        public int Count => Volatile.Read(ref _count);

        public Task SendAsync(string to, string subject, string htmlBody)
        {
            Interlocked.Increment(ref _count);   // recorded only; never delivered, content never stored or logged
            return Task.CompletedTask;
        }
    }
}
