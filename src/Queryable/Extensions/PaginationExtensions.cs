using Queryable.DynamicFilter.Core;

namespace Queryable.DynamicFilter.Extensions;

/// <summary>Montagem de <see cref="PagedResult{T}"/> a partir dos itens já buscados.</summary>
public static class PaginationExtensions
{
    /// <summary>Monta a página com o total já contado.</summary>
    public static PagedResult<T> ToPagedResult<T>(
        this IReadOnlyList<T> items,
        int page,
        int pageSize,
        long totalCount)
    {
        ArgumentNullException.ThrowIfNull(items);

        return new PagedResult<T>
        {
            Items = items,
            Meta = new PageMeta
            {
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize,
            }
        };
    }

    /// <summary>
    /// Monta a página sem contagem total, a partir de até <c>pageSize + 1</c> itens: o item extra,
    /// se veio, só indica que existe próxima página (<see cref="PageMeta.HasNext"/>) e é descartado.
    /// </summary>
    public static PagedResult<T> ToPagedResultWithoutCount<T>(
        this IReadOnlyList<T> items,
        int page,
        int pageSize)
    {
        ArgumentNullException.ThrowIfNull(items);

        bool hasNext = items.Count > pageSize;

        return new PagedResult<T>
        {
            Items = hasNext ? items.Take(pageSize).ToArray() : items,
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
