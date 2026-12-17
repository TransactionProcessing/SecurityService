using MediatR;
using TransactionProcessing.Pagination;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using SecurityService.BusinessLogic.Requests;
using SecurityService.Database;
using SecurityService.Database.DbContexts;
using SecurityService.Database.Entities;
using SecurityService.Models;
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

        await this.ScopeManager.CreateAsync(descriptor, cancellationToken);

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

    public async Task<Result<ApiScopeDetails>> Handle(SecurityServiceQueries.GetApiScopeQuery query, CancellationToken cancellationToken)
    {
        var resource = await this.DbContext.ResourceDefinitions.SingleOrDefaultAsync(definition => definition.Name == query.Name && definition.Type == ResourceType.ApiScope, cancellationToken);
        if (resource is not null)
            return Results.Ok(Factory.ConvertFrom(resource.Name, resource.DisplayName, resource.Description));

        var names = await this.GetResourceScopeNames(cancellationToken);
        var details = names.Contains(query.Name) ? await this.GetStoredScope(query.Name, cancellationToken) : null;
        return details is null
            ? new Error(ErrorType.NotFound, $"No API scope named '{query.Name}' was found.")
            : Results.Ok(details);
    }

    public async Task<Result<PagedResponse<ApiScopeDetails>>> Handle(SecurityServiceQueries.GetApiScopesQuery query, CancellationToken cancellationToken)
    {
        PaginationRequest pagination = query.Pagination ?? new();
        if (pagination.Validate() is { } error)
            return new Error(ErrorType.Validation, error);

        var definitions = await this.DbContext.ResourceDefinitions.AsNoTracking()
            .Where(definition => definition.Type == ResourceType.ApiScope).ToListAsync(cancellationToken);
        var scopes = definitions.ToDictionary(definition => definition.Name,
            definition => Factory.ConvertFrom(definition.Name, definition.DisplayName, definition.Description), StringComparer.Ordinal);
        foreach (var name in await this.GetResourceScopeNames(cancellationToken))
        {
            if (!scopes.ContainsKey(name) && await this.GetStoredScope(name, cancellationToken) is { } scope)
                scopes.Add(name, scope);
        }

        var items = scopes.Values.OrderBy(scope => scope.Name, StringComparer.Ordinal)
            .Skip((pagination.Page - 1) * pagination.PageSize).Take(pagination.PageSize).ToArray();
        return Results.Ok(PagedResponse<ApiScopeDetails>.Create(items, pagination, scopes.Count));
    }

    private async Task<HashSet<string>> GetResourceScopeNames(CancellationToken cancellationToken)
    {
        var lists = await this.DbContext.ResourceDefinitions.AsNoTracking()
            .Where(definition => definition.Type == ResourceType.ApiResource)
            .Select(definition => definition.ScopesJson).ToListAsync(cancellationToken);
        return lists.SelectMany(JsonListSerializer.Deserialize).ToHashSet(StringComparer.Ordinal);
    }

    private async Task<ApiScopeDetails?> GetStoredScope(string name, CancellationToken cancellationToken)
    {
        var scope = await this.ScopeManager.FindByNameAsync(name, cancellationToken);
        if (scope is null) return null;
        OpenIddictScopeDescriptor descriptor = new();
        await this.ScopeManager.PopulateAsync(descriptor, scope, cancellationToken);
        return Factory.ConvertFrom(name, descriptor.DisplayName, descriptor.Description);
    }
}
