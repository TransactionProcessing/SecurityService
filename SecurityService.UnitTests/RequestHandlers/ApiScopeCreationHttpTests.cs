using System.Net;
using System.Net.Http.Json;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using SecurityService.Authorization;
using SecurityService.DataTransferObjects;
using SecurityService.Endpoints;
using SecurityService.UnitTests.Infrastructure;
using Shouldly;

namespace SecurityService.UnitTests.RequestHandlers;

public sealed class ApiScopeCreationHttpTests
{
    [Fact]
    public async Task CreateApiScope_ReturnsBadRequestAndConflictForInvalidAndDuplicateNames()
    {
        using var services = TestServiceProviderFactory.Create(Guid.NewGuid().ToString(), useSqlite: true);
        using var scope = services.CreateScope();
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

        using var invalid = await client.PostAsJsonAsync("/api/apiscopes", new CreateApiScopeRequest { Name = "invalid scope" });
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await invalid.Content.ReadAsStringAsync()).ShouldContain("spaces");

        var request = new CreateApiScopeRequest { Name = "orders.read" };
        using var created = await client.PostAsJsonAsync("/api/apiscopes", request);
        created.IsSuccessStatusCode.ShouldBeTrue();
        using var duplicate = await client.PostAsJsonAsync("/api/apiscopes", request);
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await duplicate.Content.ReadAsStringAsync()).ShouldContain(request.Name);
        await app.StopAsync();
    }
}
