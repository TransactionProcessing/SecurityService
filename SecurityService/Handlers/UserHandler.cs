using MediatR;
using TransactionProcessing.Pagination;
using SecurityService.BusinessLogic.Requests;
using SecurityService.DataTransferObjects;
using SecurityService.Factories;
using SecurityService.Models;
using TransactionProcessing.UnionResults.AspNetCore;
using TransactionProcessing.UnionResults;

namespace SecurityService.Handlers;

public static class UserHandler
{
    public static async Task<Result> RequireMfa(IMediator mediator,
                                                 [System.ComponentModel.Description("Stable identity ID of the user whose MFA requirement is changed.")] string userId,
                                                 CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new SecurityServiceCommands.RequireUserMfaCommand(userId), cancellationToken);
        return result;
    }

    public static async Task<Result> RemoveMfa(IMediator mediator,
                                                [System.ComponentModel.Description("Stable identity ID of the user whose MFA requirement is removed.")] string userId,
                                                CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new SecurityServiceCommands.RemoveUserMfaCommand(userId), cancellationToken);
        return result;
    }

    public static async Task<Result> CreateUser(IMediator mediator, CreateUserRequest request, CancellationToken cancellationToken) {
        SecurityServiceCommands.CreateUserCommand command = new(request.GivenName, request.MiddleName, request.FamilyName, request.UserName, request.Password, request.EmailAddress, request.PhoneNumber, request.Claims, request.Roles);
        
        Result result = await mediator.Send(command, cancellationToken);

        return result;
    }

    public static async Task<Result<UserResponse>> GetUser(IMediator mediator,
                                              [System.ComponentModel.Description("Stable identity ID of the user to retrieve.")] string userId,
                                              CancellationToken cancellationToken) {
        SecurityServiceQueries.GetUserQuery query = new(userId);

        Result<UserDetails> result = await mediator.Send(query, cancellationToken);

        return result.Map(ModelFactory.ConvertFrom);
    }

    public static async Task<Result<PagedResponse<UserResponse>>> GetUsers(IMediator mediator, [System.ComponentModel.Description("Optional user name substring filter.")] string? userName, [System.ComponentModel.Description("One-based page number. Defaults to 1.")] int? page, [System.ComponentModel.Description("Number of items per page. Defaults to 50; maximum 200.")] int? pageSize, CancellationToken cancellationToken)
    {
        SecurityServiceQueries.GetUsersQuery query = new(userName, new(page ?? 1, pageSize ?? 50));
        Result<PagedResponse<UserDetails>> result = await mediator.Send(query, cancellationToken);
        return result.Map(value => value.Map(ModelFactory.ConvertFrom));
    }
}
