using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Trekky.Modules.Links.Api.Endpoints;
using Trekky.Modules.Links.Application.Contracts;
using Trekky.Modules.Links.Application.DocLinks;
using Trekky.Modules.Links.Infrastructure;
using Trekky.SharedKernel;

namespace Trekky.Modules.Links.Api;

/// <summary>
/// Links between entities across products (TREK-78, ADR-0043): one <c>link</c> table whose ends are EntityRefs. Starts
/// with work items ↔ docs. Owns the <c>links</c> schema.
/// </summary>
public sealed class LinksModule : IModule
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IValidator<LinkDocRequest>, LinkDocRequestValidator>();
        services.AddSingleton<IValidator<DocWorkItemsQuery>, DocWorkItemsQueryValidator>();
        services.AddLinksInfrastructure(configuration);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
        => endpoints.MapDocLinkEndpoints();
}
