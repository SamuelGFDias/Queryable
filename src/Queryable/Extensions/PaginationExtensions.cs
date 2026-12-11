using Queryable.DynamicFilter.Core;

namespace Queryable.DynamicFilter.Extensions;

public static class PaginationExtensions
{
    public static PagedResult<T> ToPagedResult<T>(
        this List<T> items,
        int page,
        int pageSize,
        int totalCount
    )
    {
        return new PagedResult<T>
        {
            Items = items,
            Meta = new PageMeta()
            {
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
            }
        };
    }

    /// <summary>
    /// Monta a página sem contagem total (<c>SkipTotalCount</c>): <paramref name="items"/> deve ter
    /// sido buscado com <c>Take(pageSize + 1)</c>. Se vier um item a mais, ele é descartado e
    /// <see cref="PageMeta.HasNext"/> fica <c>true</c>.
    /// </summary>
    public static PagedResult<T> ToPagedResultWithoutCount<T>(
        this List<T> items,
        int page,
        int pageSize
    )
    {
        ArgumentNullException.ThrowIfNull(items);

        bool hasNext = items.Count > pageSize;
        if (hasNext)
            items.RemoveRange(pageSize, items.Count - pageSize);

        return new PagedResult<T>
        {
            Items = items,
            Meta = new PageMeta
            {
                TotalCount = 0,
                Page = page,
                PageSize = pageSize,
                HasNext = hasNext,
            }
        };
    }
}
