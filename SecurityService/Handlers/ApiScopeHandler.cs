using MediatR;
using TransactionProcessing.Pagination;
using SecurityService.BusinessLogic.Requests;
using SecurityService.DataTransferObjects;
using SecurityService.Factories;
using SecurityService.Models;
using TransactionProcessing.UnionResults.AspNetCore;
using TransactionProcessing.UnionResults;

namespace SecurityService.Handlers;

public static class ApiScopeHandler
{
    public static async Task<Result> CreateApiScope(IMediator mediator, CreateApiScopeRequest request, CancellationToken cancellationToken) {
        SecurityServiceCommands.CreateApiScopeCommand command = new(request.Name, request.DisplayName, request.Description);

        Result result = await mediator.Send(command, cancellationToken);

        return result;
    }

    public static async Task<Result<ApiScopeResponse>> GetApiScope(IMediator mediator,
                                                  [System.ComponentModel.Description("Exact configured API scope name, for example orders.read.")] string name,
                                                  CancellationToken cancellationToken) {
        SecurityServiceQueries.GetApiScopeQuery query = new(name);

        Result<ApiScopeDetails> result = await mediator.Send(query, cancellationToken);

        return result.Map(ModelFactory.ConvertFrom);
    }

    public static async Task<Result<PagedResponse<ApiScopeResponse>>> GetApiScopes(IMediator mediator, [System.ComponentModel.Description("One-based page number. Defaults to 1.")] int? page, [System.ComponentModel.Description("Number of items per page. Defaults to 50; maximum 200.")] int? pageSize, CancellationToken cancellationToken)
    {
        SecurityServiceQueries.GetApiScopesQuery query = new(new(page ?? 1, pageSize ?? 50));
        Result<PagedResponse<ApiScopeDetails>> result = await mediator.Send(query, cancellationToken);
        return result.Map(value => value.Map(ModelFactory.ConvertFrom));
    }
}
