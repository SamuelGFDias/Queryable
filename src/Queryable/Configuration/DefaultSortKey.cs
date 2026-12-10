using System.Linq.Expressions;

namespace Queryable.Configuration;

/// <summary>
/// Uma chave da ordenação padrão de um tipo, declarada com
/// <c>QueryableConfiguration&lt;TEntity&gt;.DefaultSort(...)</c>: a expressão da chave e a direção.
/// Aplicada por <c>SortBuilder</c> quando o cliente não manda <c>sort</c>.
/// </summary>
public sealed record DefaultSortKey(LambdaExpression KeySelector, bool Descending);
