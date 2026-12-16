namespace TransactionProcessing.Pagination;

public sealed record PaginationRequest(int Page = 1, int PageSize = 50)
{
    public string? Validate(PaginationOptions? options = null)
    {
        options ??= new PaginationOptions();
        if (options.MaximumPageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "Maximum page size must be positive.");
        if (Page < 1) return "Page must be at least 1.";
        if (PageSize < 1 || PageSize > options.MaximumPageSize)
            return $"Page size must be between 1 and {options.MaximumPageSize}.";
        if ((long)(Page - 1) * PageSize > int.MaxValue)
            return "The requested page exceeds the supported offset range.";
        return null;
    }
}

public sealed record PaginationOptions(int MaximumPageSize = 200);
