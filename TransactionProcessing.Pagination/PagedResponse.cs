namespace TransactionProcessing.Pagination;

public sealed record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount, int TotalPages)
{
    public PagedResponse<TResult> Map<TResult>(Func<T, TResult> map) =>
        new(Items.Select(map).ToArray(), Page, PageSize, TotalCount, TotalPages);

    public static PagedResponse<T> Create(IReadOnlyList<T> items, PaginationRequest request, int totalCount) =>
        new(items, request.Page, request.PageSize, totalCount,
            (int)(((long)totalCount + request.PageSize - 1) / request.PageSize));
}
