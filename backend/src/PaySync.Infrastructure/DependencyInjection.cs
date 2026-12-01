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
using PaySync.Application.Payments;
using PaySync.Application.Reports;
using PaySync.Infrastructure.Accounts;
using PaySync.Infrastructure.Customers;
using PaySync.Infrastructure.Email;
using PaySync.Infrastructure.Identity;
using PaySync.Infrastructure.Payments;
using PaySync.Infrastructure.Persistence;
using PaySync.Infrastructure.Reports;

namespace PaySync.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

        // Scope başına okunur; Api bağlantı dizesi olmadan da başlar ve sağlığını bildirir.
        services.AddDbContext<PaySyncDbContext>((provider, options) =>
        {
            // Burada ayrıştırmak, hatalı dizenin EF dışında patlamasını sağlar; yoksa ayrıştırıcı hatası
            // ve dizenin parçaları loglanırdı.
            var connection = new NpgsqlConnectionStringBuilder(
                provider.GetRequiredService<IConfiguration>().GetConnectionString("PaySync"));
            options.UseNpgsql(connection.ConnectionString);
            // Bu olaylar istisnanın tamamını loglar ve mesaj veri alıntılayabilir. Api her başarısız isteği mesajsız loglar.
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
                // Kullanıcı adı e-posta adresi; varsayılan karakter listesi buna dar geliyor.
                options.User.AllowedUserNameCharacters = "";
            })
            .AddEntityFrameworkStores<PaySyncDbContext>();

        // Hasher PBKDF2-HMAC-SHA512 kullanır. OWASP 220.000 iterasyon ister, varsayılan 100.000.
        services.Configure<PasswordHasherOptions>(options => options.IterationCount = 220_000);

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAdminSetup, AdminSetup>();
        services.AddScoped<IRegistrationService, RegistrationService>();
        services.AddScoped<IPinService, PinService>();
        services.AddScoped<ICustomerService, CustomerService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IPaymentService, PaymentService>();
        services.AddScoped<ITransactionHistory, TransactionHistory>();
        services.AddScoped<IReportService, ReportService>();
        services.AddSingleton<PaymentProcessor>();
        services.AddSingleton<TransactionRunner>();
        services.AddScoped<PasswordCheck>();
        services.AddScoped<PinCheck>();
        services.AddScoped<VerificationCodes>();
        services.AddScoped<PinHasher>();

        services.AddOptions<LimitOptions>().BindConfiguration("Limits").ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<CodeKeys>().BindConfiguration("CodeKeys").ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PinKeys>().BindConfiguration("PinKeys").ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<SmtpOptions>().BindConfiguration("Smtp").ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<PaymentOptions>().BindConfiguration("Payments").ValidateDataAnnotations().ValidateOnStart();
        services.AddSingleton<CodeEmailSender>();
        services.AddHostedService(provider => provider.GetRequiredService<CodeEmailSender>());
        services.AddSingleton<PaymentRecovery>();
        services.AddHostedService(provider => provider.GetRequiredService<PaymentRecovery>());

        return services;
    }
}
