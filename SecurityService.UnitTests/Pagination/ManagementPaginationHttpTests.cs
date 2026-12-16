using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SecurityService.Client;
using TransactionProcessing.UnionResults;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using MediatR;
using SecurityService.Authorization;
using SecurityService.DataTransferObjects;
using SecurityService.Database.DbContexts;
using SecurityService.Endpoints;
using SecurityService.IntegrationTesting.Helpers;
using SecurityService.UnitTests.Infrastructure;
using Shouldly;
using TransactionProcessing.Pagination;

namespace SecurityService.UnitTests.Pagination;

public sealed class ManagementPaginationHttpTests
{
    [Fact]
    public async Task CollectionRoutes_ValidateAndReturnNumberedPages()
    {
        using var services = TestServiceProviderFactory.Create(Guid.NewGuid().ToString(), useSqlite: true);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        db.Roles.AddRange(new IdentityRole("Charlie"), new IdentityRole("Alpha"), new IdentityRole("Bravo"));
        await db.SaveChangesAsync();
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(scope.ServiceProvider.GetRequiredService<IMediator>());
        builder.Services.AddAuthorization(options => options.AddPolicy(
            ManagementAuthorizationPolicies.ManagementApi, policy => policy.RequireAssertion(_ => true)));
        await using var app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseAuthorization();
        app.MapManagementEndpoints();
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        foreach (var route in new[] { "users", "clients", "roles", "apiscopes", "apiresources", "identityresources" })
        {
            using var invalid = await client.GetAsync($"/api/{route}?pageSize=201");
            invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            using var invalidPage = await client.GetAsync($"/api/{route}?page=0");
            invalidPage.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        var page = await client.GetFromJsonAsync<PagedResponse<RoleResponse>>("/api/roles?page=2&pageSize=2");
        page.ShouldNotBeNull();
        page.Items.Select(role => role.RoleName).ShouldBe(new[] { "Charlie" });
        page.TotalCount.ShouldBe(3);
        page.TotalPages.ShouldBe(2);
        var empty = await client.GetFromJsonAsync<PagedResponse<UserResponse>>("/api/users");
        empty.ShouldNotBeNull();
        empty.Items.ShouldBeEmpty();
        empty.TotalPages.ShouldBe(0);
        var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var sdk = new SecurityServiceClient(_ => address, client,
            value => JsonSerializer.Serialize(value, jsonOptions),
            (json, type) => JsonSerializer.Deserialize(json, type, jsonOptions)!);
        var sdkPage = await sdk.GetRoles("test-token", CancellationToken.None, page: 2, pageSize: 2);
        sdkPage.Value.ShouldBeOfType<Success<PagedResponse<RoleResponse>>>().Value.Items
            .Select(role => role.RoleName).ShouldBe(new[] { "Charlie" });
        using var single = await client.GetAsync($"/api/roles/{page.Items[0].RoleId}");
        single.StatusCode.ShouldBe(HttpStatusCode.OK);
        db.Roles.RemoveRange(db.Roles);
        await db.SaveChangesAsync();
        var steps = new SecurityServiceSteps(sdk, "test-token");
        var requests = Enumerable.Range(1, 55)
            .Select(i => new CreateRoleRequest { RoleName = $"Role-{i:D2}" }).ToList();
        var created = await steps.GivenICreateTheFollowingRoles(requests, CancellationToken.None);
        created.Count.ShouldBe(55);
        created.Select(role => role.Item2).Distinct().Count().ShouldBe(55);
        await steps.WhenIGetTheRolesRolesDetailsAreReturnedAsFollows(
            requests.Select(request => new RoleResponse { RoleName = request.RoleName }).ToList(), CancellationToken.None);
        await app.StopAsync();
    }
}
