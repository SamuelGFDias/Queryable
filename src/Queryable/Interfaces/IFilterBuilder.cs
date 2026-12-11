using System.Linq.Expressions;
using Queryable.DynamicFilter.Filtering;

namespace Queryable.DynamicFilter.Interfaces;

public interface IFilterBuilder
{
    Expression<Func<T, bool>> BuildPredicate<T>(IDictionary<string, string> queryParams);

    /// <summary>
    /// Compila uma árvore de filtro composto (<see cref="FilterNode"/> — condições combinadas
    /// por <c>AND</c>/<c>OR</c>, com suporte a negação e aninhamento) em uma expressão de
    /// predicado.
    /// </summary>
    Expression<Func<T, bool>> BuildPredicate<T>(FilterNode filter);

    /// <summary>
    /// Combina o dicionário legado <c>campo__operador=valor</c> com uma árvore de filtro
    /// composto opcional, produzindo um único predicado.
    /// </summary>
    /// <remarks>
    /// Se <paramref name="filter"/> for <c>null</c>, só <paramref name="queryParams"/> é considerado.
    /// Com os dois preenchidos, o predicado é <c>AND(queryParams, filter)</c>.
    /// </remarks>
    Expression<Func<T, bool>> BuildPredicate<T>(IDictionary<string, string> queryParams, FilterNode? filter);
}