using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PaySync.Infrastructure.Persistence;

internal sealed class PaySyncDbContextFactory : IDesignTimeDbContextFactory<PaySyncDbContext>
{
    // Parola komut satırında görünmesin diye ortamdan okunur. Veritabanına dokunmayan
    // komutlar, örneğin "migrations add", onsuz çalışır.
    public PaySyncDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<PaySyncDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("PAYSYNC_MIGRATOR_CONNECTION"))
            .Options);
}
