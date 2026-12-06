using DatingWeb.Application.Common;
using Microsoft.EntityFrameworkCore;

namespace DatingWeb.Infrastructure.Common;

internal static class QueryablePagingExtensions
{
    public static async Task<IReadOnlyList<T>> ToPagedListAsync<T>(
        this IQueryable<T> query,
        int pageNumber,
        int pageSize,
        int totalItems,
        CancellationToken cancellationToken)
    {
        if (!PagingOptions.TryComputeSkipOffset(pageNumber, pageSize, totalItems, out var skipOffset))
        {
            return Array.Empty<T>();
        }

        return await query
            .Skip(skipOffset)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }
}
