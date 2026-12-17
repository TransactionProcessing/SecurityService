using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using SecurityService.Database;
using SecurityService.Database.DbContexts;
using SecurityService.Database.Entities;

namespace SecurityService.BusinessLogic;

public static class ApiScopeDefinitionReconciler
{
    public static async Task ReconcileAsync(SecurityServiceDbContext dbContext, IOpenIddictScopeManager scopeManager, CancellationToken cancellationToken)
    {
        var scopeLists = await dbContext.ResourceDefinitions.AsNoTracking()
            .Where(definition => definition.Type == ResourceType.ApiResource)
            .Select(definition => definition.ScopesJson).ToListAsync(cancellationToken);
        var existingNames = (await dbContext.ResourceDefinitions.AsNoTracking()
            .Where(definition => definition.Type == ResourceType.ApiScope)
            .Select(definition => definition.Name).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);

        foreach (var name in scopeLists.SelectMany(JsonListSerializer.Deserialize).Distinct(StringComparer.Ordinal))
        {
            if (existingNames.Contains(name)) continue;
            var scope = await scopeManager.FindByNameAsync(name, cancellationToken);
            if (scope is null) continue;
            OpenIddictScopeDescriptor descriptor = new();
            await scopeManager.PopulateAsync(descriptor, scope, cancellationToken);
            dbContext.ResourceDefinitions.Add(new ResourceDefinition {
                Id = Guid.NewGuid(), Name = name, DisplayName = descriptor.DisplayName,
                Description = descriptor.Description, Type = ResourceType.ApiScope
            });
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
