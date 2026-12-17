using TransactionProcessing.Pagination;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using SecurityService.BusinessLogic.Requests;
using SecurityService.UnitTests.Infrastructure;
using Shouldly;
using SecurityService.Models;
using TransactionProcessing.UnionResults;
using Microsoft.EntityFrameworkCore;
using SecurityService.Database.DbContexts;
using SecurityService.BusinessLogic;
using SecurityService.BusinessLogic.Oidc;
using OpenIddict.Abstractions;
using ResourceType = SecurityService.Database.Entities.ResourceType;

namespace SecurityService.UnitTests.RequestHandlers;

public class ApiScopeRequestHandlerTests
{
    [Fact]
    public async Task BuildScopeDisplay_WhenResourceSharesScopeName_UsesScopeMetadata()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(BuildScopeDisplay_WhenResourceSharesScopeName_UsesScopeMetadata));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var db = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        (await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("payments", "Payment access", "Scope description"))).IsSuccess().ShouldBeTrue();
        (await mediator.Send(new SecurityServiceCommands.CreateApiResourceCommand("payments", "Payment API", "Resource description", null, ["payments"], []))).IsSuccess().ShouldBeTrue();

        var display = await OidcHelpers.BuildScopeDisplay(["payments"], db, CancellationToken.None);
        var item = display.ApiScopes.ShouldHaveSingleItem();
        item.DisplayName.ShouldBe("Payment access");
        item.Description.ShouldBe("Scope description");
    }

    [Fact]
    public async Task ResourceScopes_AreListedAndRetrievedWithoutDuplicates_IncludingLegacyScopes()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(ResourceScopes_AreListedAndRetrievedWithoutDuplicates_IncludingLegacyScopes));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var db = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        var command = new SecurityServiceCommands.CreateApiResourceCommand("first", null, null, null, ["legacy", "shared"], []);
        (await mediator.Send(command)).IsSuccess().ShouldBeTrue();
        (await mediator.Send(new SecurityServiceCommands.CreateApiResourceCommand("second", null, null, null, ["shared"], []))).IsSuccess().ShouldBeTrue();
        (await db.ResourceDefinitions.CountAsync(d => d.Type == ResourceType.ApiScope)).ShouldBe(2);

        // Simulate a scope created before management definitions were recorded.
        db.ResourceDefinitions.Remove(await db.ResourceDefinitions.SingleAsync(d => d.Type == ResourceType.ApiScope && d.Name == "legacy"));
        await db.SaveChangesAsync();
        var scopeManager = scope.ServiceProvider.GetRequiredService<IOpenIddictScopeManager>();
        await ApiScopeDefinitionReconciler.ReconcileAsync(db, scopeManager, CancellationToken.None);
        await ApiScopeDefinitionReconciler.ReconcileAsync(db, scopeManager, CancellationToken.None);
        (await db.ResourceDefinitions.CountAsync(d => d.Type == ResourceType.ApiScope)).ShouldBe(2);

        var get = await mediator.Send(new SecurityServiceQueries.GetApiScopeQuery("legacy"));
        get.Value.ShouldBeOfType<Success<ApiScopeDetails>>().Value.DisplayName.ShouldBe("legacy");
        var list = await mediator.Send(new SecurityServiceQueries.GetApiScopesQuery(new PaginationRequest(1, 1)));
        var page = list.Value.ShouldBeOfType<Success<PagedResponse<ApiScopeDetails>>>().Value;
        page.TotalCount.ShouldBe(2);
        page.Items.Single().Name.ShouldBe("legacy");
        var second = await mediator.Send(new SecurityServiceQueries.GetApiScopesQuery(new PaginationRequest(2, 1)));
        second.Value.ShouldBeOfType<Success<PagedResponse<ApiScopeDetails>>>().Value.Items.Single().Name.ShouldBe("shared");
        (await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("legacy", null, null))).GetErrors().Single().ErrorType.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task ApiScopeLifecycle_CreateGetAndList_Works()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.ApiScopeLifecycle_CreateGetAndList_Works));
        var mediator = provider.GetRequiredService<IMediator>();

        var createResult = await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("payments", "Payments", "Payments API scope"));
        createResult.IsSuccess().ShouldBeTrue();

        var getResult = await mediator.Send(new SecurityServiceQueries.GetApiScopeQuery("payments"));
        getResult.IsSuccess().ShouldBeTrue();
        getResult.Value.ShouldBeOfType<Success<ApiScopeDetails>>().Value.DisplayName.ShouldBe("Payments");

        var listResult = await mediator.Send(new SecurityServiceQueries.GetApiScopesQuery());
        listResult.Value.ShouldBeOfType<Success<PagedResponse<ApiScopeDetails>>>().Value.Items.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task CreateApiScope_WhenNameMissing_ReturnsInvalid()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.CreateApiScope_WhenNameMissing_ReturnsInvalid));
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand(string.Empty, "Payments", "Payments API scope"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task CreateApiScope_WhenDuplicate_ReturnsConflict()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.CreateApiScope_WhenDuplicate_ReturnsConflict));
        var mediator = provider.GetRequiredService<IMediator>();

        (await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("payments", "Payments", "Payments API scope"))).IsSuccess().ShouldBeTrue();
        var duplicateResult = await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("payments", "Payments", "Payments API scope"));

        duplicateResult.IsSuccess().ShouldBeFalse();
        duplicateResult.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task GetApiScope_WhenMissing_ReturnsNotFound()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.GetApiScope_WhenMissing_ReturnsNotFound));
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceQueries.GetApiScopeQuery("missing-scope"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.NotFound);
    }
}
