using MediatR;
using TransactionProcessing.Pagination;
using SecurityService.Models;
using TransactionProcessing.UnionResults;

namespace SecurityService.BusinessLogic.Requests;

public static class SecurityServiceQueries
{
    public record GetClientQuery(string ClientId) : IRequest<Result<ClientDetails>>;
    public record GetClientsQuery(PaginationRequest? Pagination = null) : IRequest<Result<PagedResponse<ClientDetails>>>;

    public record GetApiScopeQuery(string Name) : IRequest<Result<ApiScopeDetails>>;
    public record GetApiScopesQuery(PaginationRequest? Pagination = null) : IRequest<Result<PagedResponse<ApiScopeDetails>>>;

    public record GetApiResourceQuery(string Name) : IRequest<Result<ApiResourceDetails>>;
    public record GetApiResourcesQuery(PaginationRequest? Pagination = null) : IRequest<Result<PagedResponse<ApiResourceDetails>>>;

    public record GetIdentityResourceQuery(string Name) : IRequest<Result<IdentityResourceDetails>>;
    public record GetIdentityResourcesQuery(PaginationRequest? Pagination = null) : IRequest<Result<PagedResponse<IdentityResourceDetails>>>;

    public record GetRoleQuery(string RoleId) : IRequest<Result<RoleDetails>>;
    public record GetRolesQuery(PaginationRequest? Pagination = null) : IRequest<Result<PagedResponse<RoleDetails>>>;
    public record GetUserQuery(string UserId) : IRequest<Result<UserDetails>>;
    public record GetUsersQuery(string? UserName, PaginationRequest? Pagination = null) : IRequest<Result<PagedResponse<UserDetails>>>;
    public record GetExternalProvidersQuery() : IRequest<Result<List<ExternalProviderDetails>>>;
    public record GetUserGrantsQuery(string UserId) : IRequest<Result<List<GrantDetails>>>;
}
