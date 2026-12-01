using System.Data.Common;
using PaySync.Application.Auth;

namespace PaySync.Api.Auth;

internal static class CreateAdminCommand
{
    public const string Name = "create-admin";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        // Parola komut satırında görünmesin diye ortamdan okunur.
        var email = Environment.GetEnvironmentVariable("PAYSYNC_ADMIN_EMAIL");
        var password = Environment.GetEnvironmentVariable("PAYSYNC_ADMIN_PASSWORD");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return Fail("Set PAYSYNC_ADMIN_EMAIL and PAYSYNC_ADMIN_PASSWORD.");
        }

        // Giriş isteğinde de aynı sınır var; daha uzun parola hiç kullanılamazdı.
        if (password.Length > LoginRequest.MaxPasswordLength)
        {
            return Fail($"The password is longer than {LoginRequest.MaxPasswordLength} characters.");
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            var errors = await scope.ServiceProvider.GetRequiredService<IAdminSetup>()
                .CreateFirstAdminAsync(email, password, CancellationToken.None);
            if (errors.Count > 0)
            {
                return Fail($"The admin was not created: {string.Join(", ", errors)}.");
            }
        }
        // Mesaj bağlantı dizesini alıntılayabilir; yalnızca hata türü gösterilir.
        catch (Exception e)
        {
            return Fail($"The admin was not created: {e.GetType().Name}, SQLSTATE {(e.GetBaseException() as DbException)?.SqlState}.");
        }

        Console.WriteLine("The admin was created.");
        return 0;
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine(message);
        return 1;
    }
}
