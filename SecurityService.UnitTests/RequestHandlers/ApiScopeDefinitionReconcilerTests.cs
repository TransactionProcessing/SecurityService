using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SecurityService.BusinessLogic;
using SecurityService.Database.DbContexts;
using SecurityService.Database.Entities;
using SecurityService.UnitTests.Infrastructure;
using Shouldly;

namespace SecurityService.UnitTests.RequestHandlers;

public class ApiScopeDefinitionReconcilerTests
{
    [Fact]
    public async Task ReconcileAsync_WhenAnotherInstanceInsertsAScope_RetriesRemainingDefinitions()
    {
        var interceptor = new ConcurrentInsertInterceptor();
        using var provider = TestServiceProviderFactory.Create(nameof(ReconcileAsync_WhenAnotherInstanceInsertsAScope_RetriesRemainingDefinitions),
            useSqlite: true, saveChangesInterceptor: interceptor);
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
        await manager.CreateAsync(new OpenIddictScopeDescriptor { Name = "first" });
        await manager.CreateAsync(new OpenIddictScopeDescriptor { Name = "second" });
        db.ResourceDefinitions.Add(new ResourceDefinition {
            Id = Guid.NewGuid(), Name = "api", Type = ResourceType.ApiResource, ScopesJson = "[\"first\",\"second\"]"
        });
        await db.SaveChangesAsync();

        interceptor.Enabled = true;
        await ApiScopeDefinitionReconciler.ReconcileAsync(db, manager, CancellationToken.None);

        interceptor.Inserted.ShouldBeTrue();
        (await db.ResourceDefinitions.CountAsync(d => d.Type == ResourceType.ApiScope)).ShouldBe(2);
    }

    private sealed class ConcurrentInsertInterceptor : SaveChangesInterceptor
    {
        public bool Enabled { get; set; }
        public bool Inserted { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (this.Enabled && !this.Inserted && eventData.Context is SecurityServiceDbContext db &&
                db.ChangeTracker.Entries<ResourceDefinition>().Any(e => e.State == EntityState.Added && e.Entity.Type == ResourceType.ApiScope))
            {
                var options = new DbContextOptionsBuilder<SecurityServiceDbContext>().UseSqlite(db.Database.GetDbConnection()).Options;
                await using var other = new SecurityServiceDbContext(options);
                other.ResourceDefinitions.Add(new ResourceDefinition { Id = Guid.NewGuid(), Name = "first", Type = ResourceType.ApiScope });
                await other.SaveChangesAsync(cancellationToken);
                this.Inserted = true;
            }

            return result;
        }
    }
}
