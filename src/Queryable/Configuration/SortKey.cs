using System.Linq.Expressions;

namespace Queryable.DynamicFilter.Configuration;

/// <summary>
/// Uma chave de ordenação resolvida: a expressão da chave e a direção. Usada pela ordenação padrão
/// (<c>QueryableConfiguration&lt;TEntity&gt;.DefaultSort(...)</c>) e pela paginação por cursor, que
/// precisa das chaves para montar o predicado "depois do último item".
/// </summary>
public sealed record SortKey(LambdaExpression KeySelector, bool Descending);
