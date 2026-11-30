using Microsoft.Extensions.DependencyInjection;
using PaySync.Infrastructure.Persistence;

namespace PaySync.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

        return services;
    }
}
