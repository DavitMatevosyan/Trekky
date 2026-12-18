using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Trekky.Modules.Links.Application.DocLinks;
using Trekky.Modules.Links.Persistence;

namespace Trekky.Modules.Links.Infrastructure;

internal static class LinksServiceCollectionExtensions
{
    public static IServiceCollection AddLinksInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddLinksPersistence(configuration);
        services.AddScoped<IDocLinkService, DocLinkService>();
        return services;
    }
}
