using MediatR;
using TransactionProcessing.Pagination;
using SecurityService.BusinessLogic.Requests;
using SecurityService.DataTransferObjects;
using SecurityService.Factories;
using SecurityService.Models;
using TransactionProcessing.UnionResults.AspNetCore;
using TransactionProcessing.UnionResults;

namespace SecurityService.Handlers;

public static class RoleHandler
{
    public static async Task<Result> RequireMfa(IMediator mediator,
                                                 [System.ComponentModel.Description("Stable identity ID of the role to update.")] string roleId,
                                                 CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new SecurityServiceCommands.RequireRoleMfaCommand(roleId), cancellationToken);
        return result;
    }

    public static async Task<Result> RemoveMfa(IMediator mediator,
                                                [System.ComponentModel.Description("Stable identity ID of the role to update.")] string roleId,
                                                CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new SecurityServiceCommands.RemoveRoleMfaCommand(roleId), cancellationToken);
        return result;
    }

    public static async Task<Result> CreateRole(IMediator mediator, CreateRoleRequest request, CancellationToken cancellationToken) {
        SecurityServiceCommands.CreateRoleCommand command = new(request.RoleName);

        Result result = await mediator.Send(command, cancellationToken);
        
        return result;
    }

    public static async Task<Result<RoleResponse>> GetRole(IMediator mediator,
                                              [System.ComponentModel.Description("Stable identity ID of the role to retrieve.")] string roleId,
                                              CancellationToken cancellationToken) {
        SecurityServiceQueries.GetRoleQuery query = new(roleId);

        Result<RoleDetails> result = await mediator.Send(query, cancellationToken);

        return result.Map(ModelFactory.ConvertFrom);
    }
    public static async Task<Result<PagedResponse<RoleResponse>>> GetRoles(IMediator mediator, [System.ComponentModel.Description("One-based page number. Defaults to 1.")] int? page, [System.ComponentModel.Description("Number of items per page. Defaults to 50; maximum 200.")] int? pageSize, CancellationToken cancellationToken)
    {
        SecurityServiceQueries.GetRolesQuery query = new(new(page ?? 1, pageSize ?? 50));
        Result<PagedResponse<RoleDetails>> result = await mediator.Send(query, cancellationToken);
        return result.Map(value => value.Map(ModelFactory.ConvertFrom));
    }
}
