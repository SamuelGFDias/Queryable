namespace Queryable.DynamicFilter.Interfaces;

public interface ISortBuilder
{
    IOrderedQueryable<T> ApplySort<T>(IQueryable<T> query, string? sortFields);

    /// <summary>
    /// Resolve o <c>sort</c> nas chaves de ordenação (ou na ordenação padrão, sem <c>sort</c>). Usado pela
    /// paginação por cursor.
    /// </summary>
    IReadOnlyList<Queryable.DynamicFilter.Configuration.SortKey> ResolveSortKeys<T>(string? sortFields);
}