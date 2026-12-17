using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using SecurityService.BusinessLogic.Requests;
using SecurityService.Database.DbContexts;
using SecurityService.UnitTests.Infrastructure;
using Shouldly;
using TransactionProcessing.UnionResults;

namespace SecurityService.UnitTests.RequestHandlers;

public class ApiScopeCreationFailureTests
{
    [Fact]
    public async Task CreateApiScope_WhenOpenIddictRejectsName_ReturnsValidationWithoutSaving()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(CreateApiScope_WhenOpenIddictRejectsName_ReturnsValidationWithoutSaving));
        using var scope = provider.CreateScope();
        var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
        var db = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        string name = "invalid scope " + Guid.NewGuid().ToString("N");
        var result = await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand(name, "private display", "private description"));

        var error = result.GetErrors().Single();
        error.ErrorType.ShouldBe(ErrorType.Validation);
        error.Message.ShouldContain("spaces");
        (await db.ResourceDefinitions.AnyAsync(d => d.Name == name)).ShouldBeFalse();
        var log = TestStaticLogger.Target.Logs.Single(message => message.Contains(name, StringComparison.Ordinal));
        log.ShouldContain("spaces");
        log.ShouldNotContain("private display");
        log.ShouldNotContain("private description");
    }

    [Fact]
    public async Task CreateApiScope_WhenOnlyOpenIddictContainsName_ReturnsConflict()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(CreateApiScope_WhenOnlyOpenIddictContainsName_ReturnsConflict));
        var manager = provider.GetRequiredService<IOpenIddictScopeManager>();
        await manager.CreateAsync(new OpenIddictScopeDescriptor { Name = "existing" });
        var mediator = provider.GetRequiredService<IMediator>();
        var result = await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("existing", null, null));
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task CreateApiScope_WhenResourceCreatedScope_ReturnsConflict()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(CreateApiScope_WhenResourceCreatedScope_ReturnsConflict));
        var mediator = provider.GetRequiredService<IMediator>();
        (await mediator.Send(new SecurityServiceCommands.CreateApiResourceCommand(
            "orders-api", null, null, null, ["orders.read"], []))).IsSuccess().ShouldBeTrue();
        var result = await mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("orders.read", null, null));
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task CreateApiScope_WhenDatabaseFails_PropagatesFailure()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(CreateApiScope_WhenDatabaseFails_PropagatesFailure),
            useSqlite: true, saveChangesInterceptor: new FailScopeSaveInterceptor());
        var mediator = provider.GetRequiredService<IMediator>();
        await Should.ThrowAsync<DbUpdateException>(() =>
            mediator.Send(new SecurityServiceCommands.CreateApiScopeCommand("valid", null, null)));
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        (await db.ResourceDefinitions.AnyAsync(d => d.Name == "valid")).ShouldBeFalse();
    }

    private sealed class FailScopeSaveInterceptor : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            throw new DbUpdateException("Injected database failure.");
    }
}
