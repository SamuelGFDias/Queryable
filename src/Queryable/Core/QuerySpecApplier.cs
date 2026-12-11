using System.Linq.Expressions;
using Queryable.DynamicFilter.Interfaces;

namespace Queryable.DynamicFilter.Core;

public class QuerySpecApplier(IFilterBuilder filterBuilder, ISortBuilder sortBuilder) : IQuerySpecApplier
{
    /// <summary>
    /// Aplica filtro e ordenação de <paramref name="spec"/> sobre <paramref name="query"/>.
    /// </summary>
    /// <remarks>
    /// Regra de combinação de filtro: se <see cref="QuerySpec{T}.Filter"/> for <c>null</c>, o
    /// comportamento é idêntico ao anterior a esta árvore — só <see cref="QuerySpec{T}.Filters"/>
    /// é considerado. Se ambos estiverem preenchidos, o predicado final é
    /// <c>AND(Filters, Filter)</c> (ver <see cref="IFilterBuilder.BuildPredicate{T}(IDictionary{string,string},Queryable.DynamicFilter.Filtering.FilterNode?)"/>).
    /// </remarks>
    public IQueryable<T> Apply<T>(IQueryable<T> query, QuerySpec<T> spec)
    {
        Expression<Func<T, bool>> predicate = filterBuilder.BuildPredicate<T>(spec.Filters, spec.Filter);
        IQueryable<T> filtered = query.Where(predicate);

        IOrderedQueryable<T> ordered = sortBuilder.ApplySort(filtered, spec.Sort);

        return ordered;
    }

    public IQueryable<T> ApplyPaged<T>(IQueryable<T> query, QuerySpec<T> spec) =>
        query.Skip(SkipCount(spec.Page, spec.PageSize)).Take(spec.PageSize);

    /// <summary>
    /// <c>(page - 1) * pageSize</c> com verificação de overflow: <c>?page=2147483647</c> faria a
    /// multiplicação em <c>int</c> dar a volta para um <c>Skip</c> negativo, que estoura dentro do
    /// provider como erro interno. Aqui vira <see cref="ArgumentException"/> (erro de entrada).
    /// </summary>
    public static int SkipCount(int page, int pageSize)
    {
        long skip = (long)(page - 1) * pageSize;
        if (skip > int.MaxValue)
            throw QueryableErrors.Create(
                QueryableErrorCodes.PageOutOfRange,
                $"Página {page} fora do intervalo suportado para o tamanho de página {pageSize}.");

        return (int)skip;
    }
}