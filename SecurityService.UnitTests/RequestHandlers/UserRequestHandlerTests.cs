using TransactionProcessing.Pagination;
using MessagingService.Client;
using MediatR;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Imposter.Abstractions;
using SecurityService.BusinessLogic;
using SecurityService.BusinessLogic.Requests;
using SecurityService.Database.DbContexts;
using SecurityService.Database.Entities;
using SecurityService.UnitTests.Infrastructure;
using Shouldly;
using SecurityService.Models;
using TransactionProcessing.UnionResults;

namespace SecurityService.UnitTests.RequestHandlers;

public class UserRequestHandlerTests
{
    [Fact]
    public async Task CreateUser_WithEmailAddress_DoesNotCreateAnInitialPassword()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.CreateUser_WithEmailAddress_DoesNotCreateAnInitialPassword));
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.CreateUserCommand(
            "Alice", null, "Tester", "alice", "SuppliedPassword1!", "alice@example.com", null,
            new Dictionary<string, string>(), new List<string>()));

        result.IsSuccess().ShouldBeTrue();
        var messagingClient = provider.GetRequiredService<IMessagingServiceClient>().ShouldBeOfType<TestMessagingServiceClient>();
        messagingClient.LastEmailRequest.ShouldNotBeNull();
        messagingClient.LastEmailRequest.Body.ShouldNotContain("SuppliedPassword1!");
        messagingClient.LastEmailRequest.Body.ShouldNotContain("Password</strong>");
        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByNameAsync("alice");
        user.ShouldNotBeNull();
        user.PasswordHash.ShouldBeNull();
    }

    [Fact]
    public async Task CreateUser_WithEmailAddressInIntegrationTestMode_UsesProvidedPasswordWhenEnabled()
    {
        using var provider = TestServiceProviderFactory.Create(
            nameof(this.CreateUser_WithEmailAddressInIntegrationTestMode_UsesProvidedPasswordWhenEnabled),
            configureOptions: options => options.UserOptions.UseProvidedPasswordForEmailUsers = true,
            environmentName: "IntegrationTest");
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.CreateUserCommand(
            "Alice", null, "Tester", "alice", "SuppliedPassword1!", "alice@example.com", null,
            new Dictionary<string, string>(), new List<string>()));

        result.IsSuccess().ShouldBeTrue();
        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByNameAsync("alice");
        user.ShouldNotBeNull();
        (await userManager.CheckPasswordAsync(user, "SuppliedPassword1!")).ShouldBeTrue();
    }

    [Fact]
    public async Task CreateUser_WithEmailAddressOutsideIntegrationTestMode_IgnoresProvidedPassword()
    {
        using var provider = TestServiceProviderFactory.Create(
            nameof(this.CreateUser_WithEmailAddressOutsideIntegrationTestMode_IgnoresProvidedPassword),
            configureOptions: options => options.UserOptions.UseProvidedPasswordForEmailUsers = true,
            environmentName: "Development");
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.CreateUserCommand(
            "Alice", null, "Tester", "alice", "SuppliedPassword1!", "alice@example.com", null,
            new Dictionary<string, string>(), new List<string>()));

        result.IsSuccess().ShouldBeTrue();
        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByNameAsync("alice");
        user.ShouldNotBeNull();
        user.PasswordHash.ShouldBeNull();
    }

    [Fact]
    public async Task UserLifecycle_CreateGetAndList_Works()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.UserLifecycle_CreateGetAndList_Works));
        var mediator = provider.GetRequiredService<IMediator>();

        await mediator.Send(new SecurityServiceCommands.CreateRoleCommand("admin"));

        var createResult = await mediator.Send(new SecurityServiceCommands.CreateUserCommand(
            "Alice",
            null,
            "Tester",
            "alice",
            "Password1!",
            "alice@example.com",
            "1234567890",
            new Dictionary<string, string> { ["merchant_id"] = "1234" },
            ["admin"]));

        createResult.IsSuccess().ShouldBeTrue();

        var listResult = await mediator.Send(new SecurityServiceQueries.GetUsersQuery("ali"));
        listResult.Value.ShouldBeOfType<Success<PagedResponse<UserDetails>>>().Value.Items.ShouldHaveSingleItem();

        var getResult = await mediator.Send(new SecurityServiceQueries.GetUserQuery(listResult.Value.ShouldBeOfType<Success<PagedResponse<UserDetails>>>().Value.Items.First().UserId));
        getResult.IsSuccess().ShouldBeTrue();
        getResult.Value.ShouldBeOfType<Success<UserDetails>>().Value.Claims["merchant_id"].ShouldBe("1234");

        
    }

    [Fact]
    public async Task CreateUser_WhenDuplicate_ReturnsConflict()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.CreateUser_WhenDuplicate_ReturnsConflict));
        var mediator = provider.GetRequiredService<IMediator>();

        await mediator.Send(new SecurityServiceCommands.CreateRoleCommand("admin"));
        var command = new SecurityServiceCommands.CreateUserCommand(
            "Alice",
            null,
            "Tester",
            "alice",
            "Password1!",
            "alice@example.com",
            "1234567890",
            new Dictionary<string, string> { ["merchant_id"] = "1234" },
            ["admin"]);

        (await mediator.Send(command)).IsSuccess().ShouldBeTrue();
        var duplicateResult = await mediator.Send(command);

        duplicateResult.IsSuccess().ShouldBeFalse();
        duplicateResult.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task CreateUser_WhenRoleAssignmentFails_RollsBackCreatedUser()
    {
        using var provider = TestServiceProviderFactory.Create(nameof(this.CreateUser_WhenRoleAssignmentFails_RollsBackCreatedUser));
        var mediator = provider.GetRequiredService<IMediator>();

        var createResult = await mediator.Send(new SecurityServiceCommands.CreateUserCommand(
            "Alice",
            null,
            "Tester",
            "alice",
            "Password1!",
            "alice@example.com",
            "1234567890",
            new Dictionary<string, string> { ["merchant_id"] = "1234" },
            ["missing-role"]));

        createResult.IsSuccess().ShouldBeFalse();

        var listResult = await mediator.Send(new SecurityServiceQueries.GetUsersQuery("alice"));
        listResult.Value.ShouldBeOfType<Success<PagedResponse<UserDetails>>>().Value.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task ConfirmUserEmailAddress_UsesResolvedMediatorAndConfirmsUser()
    {
        var user = new ApplicationUser
        {
            UserName = "alice",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync(user);
        userManager.ConfirmEmailAsync(user, "token-123")
            .ReturnsAsync(IdentityResult.Success);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ConfirmUserEmailAddress_UsesResolvedMediatorAndConfirmsUser), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ConfirmUserEmailAddressCommand("alice", "token-123"));

        result.IsSuccess().ShouldBeTrue();
        userManager.FindByNameAsync("alice").Called(Count.Once());
        userManager.ConfirmEmailAsync(user, "token-123").Called(Count.Once());
    }

    [Fact]
    public async Task ConfirmUserEmailAddress_WhenUserMissing_ReturnsNotFound()
    {
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync((ApplicationUser?)null);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ConfirmUserEmailAddress_WhenUserMissing_ReturnsNotFound), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ConfirmUserEmailAddressCommand("alice", "token-123"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task ConfirmUserEmailAddress_WhenConfirmationFails_ReturnsFailure()
    {
        var user = new ApplicationUser
        {
            UserName = "alice",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync(user);
        userManager.ConfirmEmailAsync(user, "token-123")
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "bad token" }));

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ConfirmUserEmailAddress_WhenConfirmationFails_ReturnsFailure), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ConfirmUserEmailAddressCommand("alice", "token-123"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Failure);
    }

    [Fact]
    public async Task SendWelcomeEmail_UsesResolvedMediatorAndSendsEmail()
    {
        var user = new ApplicationUser
        {
            UserName = "alice+ops@example.com",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice+ops@example.com")
            .ReturnsAsync(user);
        userManager.GeneratePasswordResetTokenAsync(user)
            .ReturnsAsync("activation-token");

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.SendWelcomeEmail_UsesResolvedMediatorAndSendsEmail), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.SendWelcomeEmailCommand("alice+ops@example.com"));
        var messagingClient = provider.GetRequiredService<IMessagingServiceClient>().ShouldBeOfType<TestMessagingServiceClient>();

        result.IsSuccess().ShouldBeTrue();
        userManager.FindByNameAsync("alice+ops@example.com").Called(Count.Once());
        userManager.GeneratePasswordResetTokenAsync(user).Called(Count.Once());
        messagingClient.LastEmailRequest.ShouldNotBeNull();
        messagingClient.LastEmailRequest.Subject.ShouldBe("Welcome to Transaction Processing");
        messagingClient.LastEmailRequest.ToAddresses.ShouldContain("alice@example.com");
        messagingClient.LastEmailRequest.Body.ShouldContain("userName=alice%2Bops@example.com");
        messagingClient.LastEmailRequest.Body.ShouldContain("activation-token");
        messagingClient.LastEmailRequest.Body.ShouldNotContain("Password</strong>");
    }

    [Fact]
    public async Task SendWelcomeEmail_WhenUserMissing_ReturnsNotFound()
    {
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice").ReturnsAsync((ApplicationUser?)null);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.SendWelcomeEmail_WhenUserMissing_ReturnsNotFound), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.SendWelcomeEmailCommand("alice"));

        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.NotFound);
        userManager.GeneratePasswordResetTokenAsync(Arg<ApplicationUser>.Any()).Called(Count.Never());
    }

    [Fact]
    public async Task ProcessAccountActivation_UsesTokenToSetPassword()
    {
        var user = new ApplicationUser
        {
            UserName = "alice",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync(user);
        userManager.ResetPasswordAsync(user, "activation-token", "NewPassword1!")
            .ReturnsAsync(IdentityResult.Success);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessAccountActivation_UsesTokenToSetPassword), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessAccountActivationCommand("alice", "activation-token", "NewPassword1!"));

        result.IsSuccess().ShouldBeTrue();
        userManager.ResetPasswordAsync(user, "activation-token", "NewPassword1!").Called(Count.Once());
    }

    [Fact]
    public async Task ProcessAccountActivation_WhenTokenIsInvalid_ReturnsFailure()
    {
        var user = new ApplicationUser { UserName = "alice", Email = "alice@example.com" };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice").ReturnsAsync(user);
        userManager.ResetPasswordAsync(user, "invalid-token", "NewPassword1!")
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "invalid token" }));

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessAccountActivation_WhenTokenIsInvalid_ReturnsFailure), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessAccountActivationCommand("alice", "invalid-token", "NewPassword1!"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrorMessage().ShouldBe("The account activation link is invalid or has expired.");
    }

    [Fact]
    public async Task ProcessPasswordResetRequest_UsesResolvedMediatorAndSendsEmail()
    {
        var user = new ApplicationUser
        {
            UserName = "alice+ops@example.com",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice+ops@example.com")
            .ReturnsAsync(user);
        userManager.GeneratePasswordResetTokenAsync(user)
            .ReturnsAsync("token+/=");

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessPasswordResetRequest_UsesResolvedMediatorAndSendsEmail), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessPasswordResetRequestCommand("alice+ops@example.com", "alice", "test-client-id"));
        var messagingClient = provider.GetRequiredService<IMessagingServiceClient>().ShouldBeOfType<TestMessagingServiceClient>();

        result.IsSuccess().ShouldBeTrue();
        userManager.FindByNameAsync("alice+ops@example.com").Called(Count.Once());
        userManager.GeneratePasswordResetTokenAsync(user).Called(Count.Once());
        messagingClient.LastEmailRequest.ShouldNotBeNull();
        messagingClient.LastEmailRequest.Subject.ShouldBe("Password Reset Requested");
        messagingClient.LastEmailRequest.ToAddresses.ShouldContain("alice@example.com");
        messagingClient.LastEmailRequest.Body.ShouldContain("/Account/ResetPassword?userName=alice%2Bops@example.com&resetToken=token%2B%2F%3D&clientId=test-client-id");
    }

    [Fact]
    public async Task ProcessPasswordResetRequest_WhenUserMissing_ReturnsSuccessAndDoesNotSendEmail()
    {
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync((ApplicationUser?)null);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessPasswordResetRequest_WhenUserMissing_ReturnsSuccessAndDoesNotSendEmail), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();
        var messagingClient = provider.GetRequiredService<IMessagingServiceClient>().ShouldBeOfType<TestMessagingServiceClient>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessPasswordResetRequestCommand("alice", "alice", "test-client-id"));

        result.IsSuccess().ShouldBeTrue();
        userManager.GeneratePasswordResetTokenAsync(Arg<ApplicationUser>.Any()).Called(Count.Never());
        messagingClient.LastEmailRequest.ShouldBeNull();
    }

    [Fact]
    public async Task ProcessPasswordResetConfirmation_UsesResolvedMediatorAndReturnsClientUri()
    {
        var user = new ApplicationUser
        {
            UserName = "alice",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync(user);
        userManager.ResetPasswordAsync(user, "token-123", "NewPassword1!")
            .ReturnsAsync(IdentityResult.Success);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessPasswordResetConfirmation_UsesResolvedMediatorAndReturnsClientUri), userManager.Instance(), signInManager.Instance());
        await SeedClientAsync(provider, "test-client-id", "http://localhost/app");
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessPasswordResetConfirmationCommand("alice", "token-123", "NewPassword1!", "test-client-id"));

        result.IsSuccess().ShouldBeTrue();
        result.Value.ShouldBeOfType<Success<string>>().Value.ShouldBe("http://localhost/app");
        userManager.FindByNameAsync("alice").Called(Count.Once());
        userManager.ResetPasswordAsync(user, "token-123", "NewPassword1!").Called(Count.Once());
    }

    [Fact]
    public async Task ProcessPasswordResetConfirmation_WhenUserMissing_ReturnsNotFound()
    {
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync((ApplicationUser?)null);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessPasswordResetConfirmation_WhenUserMissing_ReturnsNotFound), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessPasswordResetConfirmationCommand("alice", "token-123", "NewPassword1!", "test-client-id"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.NotFound);
        userManager.ResetPasswordAsync(Arg<ApplicationUser>.Any(), Arg<string>.Any(), Arg<string>.Any()).Called(Count.Never());
    }

    [Fact]
    public async Task ProcessPasswordResetConfirmation_WhenResetFails_ReturnsFailure()
    {
        var user = new ApplicationUser
        {
            UserName = "alice",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync(user);
        userManager.ResetPasswordAsync(user, "token-123", "NewPassword1!")
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "bad token" }));

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessPasswordResetConfirmation_WhenResetFails_ReturnsFailure), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessPasswordResetConfirmationCommand("alice", "token-123", "NewPassword1!", "test-client-id"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Failure);
    }

    [Fact]
    public async Task ProcessPasswordResetConfirmation_WhenClientMissing_ReturnsInvalid()
    {
        var user = new ApplicationUser
        {
            UserName = "alice",
            Email = "alice@example.com"
        };
        var userManager = IdentityMocks.CreateUserManager();
        userManager.FindByNameAsync("alice")
            .ReturnsAsync(user);
        userManager.ResetPasswordAsync(user, "token-123", "NewPassword1!")
            .ReturnsAsync(IdentityResult.Success);

        var signInManager = IdentityMocks.CreateSignInManager(userManager);
        using var provider = TestServiceProviderFactory.Create(nameof(this.ProcessPasswordResetConfirmation_WhenClientMissing_ReturnsInvalid), userManager.Instance(), signInManager.Instance());
        var mediator = provider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new SecurityServiceCommands.ProcessPasswordResetConfirmationCommand("alice", "token-123", "NewPassword1!", "missing-client-id"));

        result.IsSuccess().ShouldBeFalse();
        result.GetErrors().Single().ErrorType.ShouldBe(ErrorType.Validation);
    }

    private static async Task SeedClientAsync(ServiceProvider provider, string clientId, string clientUri)
    {
        using var scope = provider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<SecurityServiceDbContext>();
        dbContext.ClientDefinitions.Add(new ClientDefinition
        {
            Id = Guid.NewGuid(),
            ClientId = clientId,
            ClientName = clientId,
            ClientUri = clientUri,
            ClientType = "confidential"
        });
        await dbContext.SaveChangesAsync();
    }
}
