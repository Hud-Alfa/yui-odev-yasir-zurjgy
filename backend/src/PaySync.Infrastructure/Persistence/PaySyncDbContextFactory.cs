using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PaySync.Infrastructure.Persistence;

/// <summary>Used by dotnet-ef and the migration bundle, never by the Api.</summary>
internal sealed class PaySyncDbContextFactory : IDesignTimeDbContextFactory<PaySyncDbContext>
{
    // Read from the environment so the password never appears on the command line. Commands
    // that do not touch a database, such as "migrations add", work without it.
    public PaySyncDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PaySyncDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("PAYSYNC_MIGRATOR_CONNECTION"))
            .Options);
}
