using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Trekky.Modules.GitHub.Api.Endpoints;
using Trekky.Modules.GitHub.Application.Connections;
using Trekky.Modules.GitHub.Application.Contracts;
using Trekky.Modules.GitHub.Application.Docs;
using Trekky.Modules.GitHub.Application.Edits;
using Trekky.Modules.GitHub.Application.Repositories;
using Trekky.Modules.GitHub.Infrastructure;
using Trekky.SharedKernel;

namespace Trekky.Modules.GitHub.Api;

/// <summary>
/// The Trekky GitHub App connection (TREK-74, ADR-0028): installations per organization and each project's docs
/// repository; the docs viewer that reads them (TREK-75, ADR-0033) and the editor that submits changes as pull requests
/// (TREK-76, ADR-0035); the webhooks that make work items follow their pull requests (TREK-79, ADR-0045). Owns the
/// <c>github</c> schema.
/// </summary>
public sealed class GitHubModule : IModule
{
    public void RegisterServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IValidator<ConnectGitHubRequest>, ConnectGitHubRequestValidator>();
        services.AddSingleton<IValidator<LinkProjectRepositoryRequest>, LinkProjectRepositoryRequestValidator>();
        services.AddSingleton<IValidator<SearchDocsQuery>, SearchDocsQueryValidator>();
        services.AddSingleton<IValidator<CreateDocDraftRequest>, CreateDocDraftRequestValidator>();
        services.AddSingleton<IValidator<SaveDocDraftRequest>, SaveDocDraftRequestValidator>();
        services.AddSingleton<IValidator<SubmitDocDraftRequest>, SubmitDocDraftRequestValidator>();
        services.AddSingleton<IValidator<MoveDocRequest>, MoveDocRequestValidator>();
        services.AddGitHubInfrastructure(configuration);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGitHubConnectionEndpoints();
        endpoints.MapProjectRepositoryEndpoints();
        endpoints.MapDocsEndpoints();
        endpoints.MapDocEditEndpoints();
        endpoints.MapWebhookEndpoints();
    }
}
