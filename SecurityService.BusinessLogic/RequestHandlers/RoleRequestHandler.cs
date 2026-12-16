using MediatR;
using TransactionProcessing.Pagination;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SecurityService.BusinessLogic.Requests;
using SecurityService.Models;
using TransactionProcessing.UnionResults;

namespace SecurityService.BusinessLogic.RequestHandlers;

public sealed class RoleRequestHandler :
    IRequestHandler<SecurityServiceCommands.CreateRoleCommand, Result>,
    IRequestHandler<SecurityServiceQueries.GetRoleQuery, Result<RoleDetails>>,
    IRequestHandler<SecurityServiceQueries.GetRolesQuery, Result<PagedResponse<RoleDetails>>>
{
    private readonly RoleManager<IdentityRole> RoleManager;

    public RoleRequestHandler(RoleManager<IdentityRole> roleManager)
    {
        this.RoleManager = roleManager;
    }

    public async Task<Result> Handle(SecurityServiceCommands.CreateRoleCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.Name))
        {
            return Results.Validation("Role name is required.");
        }

        if (await this.RoleManager.RoleExistsAsync(command.Name))
        {
            return Results.Conflict($"A role named '{command.Name}' already exists.");
        }

        var role = new IdentityRole(command.Name);
        var result = await this.RoleManager.CreateAsync(role);
        if (result.Succeeded == false)
        {
            return Results.Validation(string.Join("; ", result.Errors.Select(error => error.Description)));
        }

        return Results.Ok();
    }

    public async Task<Result<RoleDetails>> Handle(SecurityServiceQueries.GetRoleQuery query, CancellationToken cancellationToken)
    {
        var role = await this.RoleManager.Roles.SingleOrDefaultAsync(item => item.Id == query.RoleId, cancellationToken);
        return role is null
            ? new Error(ErrorType.NotFound, $"No role found with id '{query.RoleId}'.")
            : Results.Ok(new RoleDetails(role.Id, role.Name!));
    }

    public async Task<Result<PagedResponse<RoleDetails>>> Handle(SecurityServiceQueries.GetRolesQuery query, CancellationToken cancellationToken)
    {
        PaginationRequest pagination = query.Pagination ?? new();
        if (pagination.Validate() is { } error)
            return new Error(ErrorType.Validation, error);

        var page = await this.RoleManager.Roles.AsNoTracking().OrderBy(role => role.Name).ThenBy(role => role.Id)
            .Paginate(pagination, cancellationToken);
        return Results.Ok(page.Map(role => new RoleDetails(role.Id, role.Name!)));
    }
}
