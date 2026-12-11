namespace Queryable.DynamicFilter.Interfaces;

public interface ISortBuilder
{
    IOrderedQueryable<T> ApplySort<T>(IQueryable<T> query, string? sortFields);

    /// <summary>
    /// Resolve o <c>sort</c> nas chaves de ordenação (ou na ordenação padrão, sem <c>sort</c>). Usado pela
    /// paginação por cursor. Implementação padrão (aditiva) lança <see cref="NotSupportedException"/>;
    /// <c>SortBuilder</c> sobrescreve.
    /// </summary>
    IReadOnlyList<Queryable.DynamicFilter.Configuration.SortKey> ResolveSortKeys<T>(string? sortFields) =>
        throw new NotSupportedException("Esta implementação de ISortBuilder não resolve chaves de ordenação.");
}