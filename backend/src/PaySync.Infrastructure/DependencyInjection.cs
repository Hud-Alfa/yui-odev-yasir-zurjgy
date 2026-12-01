using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using PaySync.Application.Accounts;
using PaySync.Application.Auth;
using PaySync.Application.Common;
using PaySync.Application.Customers;
using PaySync.Infrastructure.Accounts;
using PaySync.Infrastructure.Customers;
using PaySync.Infrastructure.Email;
using PaySync.Infrastructure.Identity;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

        // Read per scope, so the Api starts and reports its health without a connection string.
        services.AddDbContext<PaySyncDbContext>((provider, options) =>
        {
            // Parsing here makes a malformed string fail outside EF, which would log the parser
            // error and with it parts of the string.
            var connection = new NpgsqlConnectionStringBuilder(
                provider.GetRequiredService<IConfiguration>().GetConnectionString("PaySync"));
            options.UseNpgsql(connection.ConnectionString);
            // These events log the whole exception, and its message can quote data. The Api logs
            // every failed request without the message.
            options.ConfigureWarnings(warnings => warnings.Ignore(
                CoreEventId.QueryIterationFailed, CoreEventId.SaveChangesFailed, RelationalEventId.ExecuteUpdateFailed));
        });

        services.AddIdentityCore<User>(options =>
            {
                options.Password.RequiredLength = 12;
                options.Password.RequiredUniqueChars = 5;
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
                options.User.RequireUniqueEmail = true;
                // The user name is the email address, which the default character list is too narrow for.
                options.User.AllowedUserNameCharacters = "";
            })
            .AddEntityFrameworkStores<PaySyncDbContext>();

        // The hasher uses PBKDF2-HMAC-SHA512. OWASP asks for 220,000 iterations, the default is 100,000.
        services.Configure<PasswordHasherOptions>(options => options.IterationCount = 220_000);

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAdminSetup, AdminSetup>();
        services.AddScoped<IRegistrationService, RegistrationService>();
        services.AddScoped<IPinService, PinService>();
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<PasswordCheck>();
        services.AddScoped<PinCheck>();
        services.AddScoped<VerificationCodes>();
        services.AddScoped<PinHasher>();

        services.AddOptions<LimitOptions>().BindConfiguration("Limits").ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<CodeKeys>().BindConfiguration("CodeKeys").ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PinKeys>().BindConfiguration("PinKeys").ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SmtpOptions>().BindConfiguration("Smtp").ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<CodeEmailSender>();
        services.AddHostedService(provider => provider.GetRequiredService<CodeEmailSender>());

        return services;
    }
}
