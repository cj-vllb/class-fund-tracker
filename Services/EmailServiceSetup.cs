namespace ClassFundTracker.Services;

// Chooses and validates the email setup.
//
//   Development  Smtp settings complete  -> SmtpEmailService (real email, e.g. for testing)
//                Smtp settings missing   -> ConsoleEmailService (nothing sent, nothing sensitive logged)
//                App:PublicBaseUrl       -> optional; http or https; falls back to the request address
//   Other envs   Smtp settings complete  -> SmtpEmailService, otherwise the app refuses to start
//                App:PublicBaseUrl       -> required, https, otherwise the app refuses to start
public static class EmailServiceSetup
{
    public static IServiceCollection AddFundoEmail(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var isDevelopment = environment.IsDevelopment();

        var smtp = services.AddOptions<SmtpOptions>().Bind(configuration.GetSection(SmtpOptions.SectionName));
        var urls = services.AddOptions<PublicUrlOptions>().Bind(configuration.GetSection(PublicUrlOptions.SectionName));

        var smtpConfigured = configuration.GetSection(SmtpOptions.SectionName).Get<SmtpOptions>()?.IsComplete == true;

        if (smtpConfigured || !isDevelopment)
        {
            smtp.Validate(o => o.IsComplete,
                    "Email is not configured: set Smtp:SenderEmail, Smtp:Username and Smtp:Password " +
                    "(App Service application settings Smtp__SenderEmail, Smtp__Username, Smtp__Password).")
                .ValidateOnStart();

            services.AddScoped<IEmailService, SmtpEmailService>();
        }
        else
        {
            services.AddScoped<IEmailService, ConsoleEmailService>();
        }

        if (isDevelopment)
        {
            urls.Validate(o => string.IsNullOrWhiteSpace(o.PublicBaseUrl) || PublicUrlOptions.IsValidBaseUrl(o.PublicBaseUrl, allowHttp: true),
                    "App:PublicBaseUrl must be an absolute http(s) address without a path, e.g. https://localhost:7155.")
                .ValidateOnStart();
        }
        else
        {
            urls.Validate(o => PublicUrlOptions.IsValidBaseUrl(o.PublicBaseUrl, allowHttp: false),
                    "App:PublicBaseUrl must be set to the site's https address without a path " +
                    "(App Service application setting App__PublicBaseUrl).")
                .ValidateOnStart();
        }

        return services;
    }
}
