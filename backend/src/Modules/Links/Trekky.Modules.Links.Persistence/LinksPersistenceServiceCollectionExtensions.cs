using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Trekky.Persistence.Outbox;
using Trekky.Persistence.Registration;

namespace Trekky.Modules.Links.Persistence;

internal static class LinksPersistenceServiceCollectionExtensions
{
    /// <summary>The links schema's DbContext (RLS-aware, ADR-0002) and its outbox (drained into the activity log).</summary>
    public static IServiceCollection AddLinksPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddModuleDbContext<LinksDbContext>(configuration, LinksDbContext.Schema);
        services.AddModuleOutbox(LinksDbContext.Schema);
        return services;
    }
}
