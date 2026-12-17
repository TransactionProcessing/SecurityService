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
        List<ResourceDefinition> pending = [];

        foreach (var name in scopeLists.SelectMany(JsonListSerializer.Deserialize).Distinct(StringComparer.Ordinal))
        {
            if (existingNames.Contains(name)) continue;
            var scope = await scopeManager.FindByNameAsync(name, cancellationToken);
            if (scope is null) continue;
            OpenIddictScopeDescriptor descriptor = new();
            await scopeManager.PopulateAsync(descriptor, scope, cancellationToken);
            pending.Add(new ResourceDefinition {
                Id = Guid.NewGuid(), Name = name, DisplayName = descriptor.DisplayName,
                Description = descriptor.Description, Type = ResourceType.ApiScope
            });
        }

        dbContext.ResourceDefinitions.AddRange(pending);
        while (pending.Count > 0)
        {
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return;
            }
            catch (DbUpdateException ex) when (ex.Entries.Count > 0 && ex.Entries.All(entry =>
                entry.Entity is ResourceDefinition definition && pending.Contains(definition)))
            {
                // A competing instance may have inserted some of the same definitions.
                var persistedNames = (await dbContext.ResourceDefinitions.AsNoTracking()
                    .Where(definition => definition.Type == ResourceType.ApiScope)
                    .Select(definition => definition.Name).ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
                var duplicates = pending.Where(definition => persistedNames.Contains(definition.Name)).ToList();
                if (duplicates.Count == 0) throw;

                foreach (var duplicate in duplicates)
                {
                    dbContext.Entry(duplicate).State = EntityState.Detached;
                    pending.Remove(duplicate);
                }
            }
        }
    }
}
