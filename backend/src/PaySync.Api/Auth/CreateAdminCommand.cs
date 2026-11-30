using System.Data.Common;
using PaySync.Application.Auth;

namespace PaySync.Api.Auth;

/// <summary>Creates the first admin, then exits. Run it as <c>PaySync.Api create-admin</c>.</summary>
internal static class CreateAdminCommand
{
    public const string Name = "create-admin";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        // Read from the environment so the password never appears on the command line.
        var email = Environment.GetEnvironmentVariable("PAYSYNC_ADMIN_EMAIL");
        var password = Environment.GetEnvironmentVariable("PAYSYNC_ADMIN_PASSWORD");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return Fail("Set PAYSYNC_ADMIN_EMAIL and PAYSYNC_ADMIN_PASSWORD.");
        }

        // The login request has the same limit, so a longer password could never be used.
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
        // Messages can quote the connection string, so only the kind of error is shown.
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
