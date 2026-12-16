# Management API pagination

The collection endpoints for users, clients, roles, API scopes, API resources and identity resources return a paged object. This replaces the previous JSON array and requires consumers to read `items`.

```http
GET /api/roles?page=2&pageSize=3
```

```json
{
  "items": [{ "roleId": "example-id", "roleName": "Reader" }],
  "page": 2,
  "pageSize": 3,
  "totalCount": 4,
  "totalPages": 2
}
```

Pages start at 1. The default size is 50 and the maximum is 200. Invalid values and offsets exceeding the supported integer range return HTTP 400. Pages beyond the end return an empty `items` array with the filtered totals. An empty collection has zero total pages. The users endpoint continues to support its existing `userName` filter.

Consumers using SecurityService.Client should read the `Items` property of the successful paged response and request subsequent pages through the optional `page` and `pageSize` arguments. Concurrent changes can shift records between pages.

## Reusing the library

Reference the TransactionProcessing.Pagination project. Supply an ordered EF Core query with a unique tie-breaker:

```csharp
using TransactionProcessing.Pagination;

var page = await dbContext.Users.AsNoTracking()
    .OrderBy(user => user.UserName).ThenBy(user => user.Id)
    .Paginate(new PaginationRequest(1, 50),
        user => new { user.Id, user.UserName }, cancellationToken);
```

Use `PaginationRequest.Validate` to translate invalid requests to the caller's error format. The extension throws for invalid requests. Pass `PaginationOptions` to configure the maximum size. The project can be packed independently for future extraction.
