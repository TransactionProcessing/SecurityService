using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace TransactionProcessing.Pagination;

public static class PaginationExtensions
{
    public static Task<PagedResponse<T>> Paginate<T>(
        this IOrderedQueryable<T> query, PaginationRequest request,
        CancellationToken cancellationToken = default, PaginationOptions? options = null) =>
        query.Paginate(request, item => item, cancellationToken, options);

    public static async Task<PagedResponse<TResult>> Paginate<T, TResult>(
        this IOrderedQueryable<T> query, PaginationRequest request,
        Expression<Func<T, TResult>> selector, CancellationToken cancellationToken = default,
        PaginationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(selector);
        var error = request.Validate(options);
        if (error is not null) throw new ArgumentOutOfRangeException(nameof(request), error);

        var totalCount = await query.CountAsync(cancellationToken);
        var offset = (int)((long)(request.Page - 1) * request.PageSize);
        var items = await query.Skip(offset).Take(request.PageSize).Select(selector).ToListAsync(cancellationToken);
        return PagedResponse<TResult>.Create(items, request, totalCount);
    }
}
