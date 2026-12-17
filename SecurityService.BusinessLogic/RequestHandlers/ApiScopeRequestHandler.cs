using MediatR;
using TransactionProcessing.Pagination;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using SecurityService.BusinessLogic.Requests;
using SecurityService.Database.DbContexts;
using SecurityService.Database.Entities;
using SecurityService.Models;
using TransactionProcessing.Shared.Logger;
using TransactionProcessing.UnionResults;
using ResourceType = SecurityService.Database.Entities.ResourceType;

namespace SecurityService.BusinessLogic.RequestHandlers;

public sealed class ApiScopeRequestHandler :
    IRequestHandler<SecurityServiceCommands.CreateApiScopeCommand, Result>,
    IRequestHandler<SecurityServiceQueries.GetApiScopeQuery, Result<ApiScopeDetails>>,
    IRequestHandler<SecurityServiceQueries.GetApiScopesQuery, Result<PagedResponse<ApiScopeDetails>>>
{
    private readonly SecurityServiceDbContext DbContext;
    private readonly IOpenIddictScopeManager ScopeManager;

    public ApiScopeRequestHandler(SecurityServiceDbContext dbContext, IOpenIddictScopeManager scopeManager)
    {
        this.DbContext = dbContext;
        this.ScopeManager = scopeManager;
    }

    public async Task<Result> Handle(SecurityServiceCommands.CreateApiScopeCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            return Results.Validation("Scope name is required.");
        }

        if (await this.DbContext.ResourceDefinitions.AnyAsync(resource => resource.Name == command.Name && resource.Type == ResourceType.ApiScope, cancellationToken)
            || await this.ScopeManager.FindByNameAsync(command.Name, cancellationToken) is not null)
        {
            return Results.Conflict($"An API scope named '{command.Name}' already exists.");
        }

        var descriptor = new OpenIddictScopeDescriptor
        {
            Name = command.Name,
            DisplayName = command.DisplayName,
            Description = command.Description
        };

        try
        {
            await this.ScopeManager.CreateAsync(descriptor, cancellationToken);
        }
        catch (OpenIddictExceptions.ValidationException)
        {
            // Recheck for a scope created after the initial lookup.
            bool duplicate = await this.ScopeManager.FindByNameAsync(command.Name, cancellationToken) is not null;
            string detail = duplicate
                ? "An API scope with this name already exists."
                : command.Name.Contains(' ')
                    ? "Scope names cannot contain spaces."
                    : "OpenIddict rejected the scope definition.";

            // OpenIddict validation messages can contain arbitrary custom validator data.
            Logger.LogWarning("API scope creation failed for {ScopeName}: {ValidationDetail}",
                SanitizeScopeName(command.Name), detail);

            return duplicate ? Results.Conflict(detail) : Results.Validation(detail);
        }

        var resource = new ResourceDefinition
        {
            Id = Guid.NewGuid(),
            Name = command.Name,
            DisplayName = command.DisplayName,
            Description = command.Description,
            Type = ResourceType.ApiScope
        };

        await this.DbContext.ResourceDefinitions.AddAsync(resource, cancellationToken);
        await this.DbContext.SaveChangesAsync(cancellationToken);

        return Results.Ok();
    }

    private static string SanitizeScopeName(string name) =>
        new(name.Take(128).Select(character => char.IsControl(character) ? '_' : character).ToArray());

    public async Task<Result<ApiScopeDetails>> Handle(SecurityServiceQueries.GetApiScopeQuery query, CancellationToken cancellationToken)
    {
        var resource = await this.DbContext.ResourceDefinitions.SingleOrDefaultAsync(definition => definition.Name == query.Name && definition.Type == ResourceType.ApiScope, cancellationToken);
        return resource is null
            ? new Error(ErrorType.NotFound, $"No API scope named '{query.Name}' was found.")
            : Results.Ok(Factory.ConvertFrom(resource.Name, resource.DisplayName, resource.Description));
    }

    public async Task<Result<PagedResponse<ApiScopeDetails>>> Handle(SecurityServiceQueries.GetApiScopesQuery query, CancellationToken cancellationToken)
    {
        PaginationRequest pagination = query.Pagination ?? new();
        if (pagination.Validate() is { } error)
            return new Error(ErrorType.Validation, error);

        var page = await this.DbContext.ResourceDefinitions.AsNoTracking().Where(definition => definition.Type == ResourceType.ApiScope)
            .OrderBy(definition => definition.Name).ThenBy(definition => definition.Id).Paginate(pagination, cancellationToken);
        return Results.Ok(page.Map(resource => Factory.ConvertFrom(resource.Name, resource.DisplayName, resource.Description)));
    }
}
