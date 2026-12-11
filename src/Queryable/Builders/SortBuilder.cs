using System.Linq.Expressions;
using System.Reflection;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Interfaces;

namespace Queryable.DynamicFilter.Builders;

public class SortBuilder : ISortBuilder
{
    // Instância padrão compartilhada, usada pelo construtor sem parâmetros, para que o
    // cache do provider também valha para consumidores que instanciam SortBuilder
    // diretamente (fora do container de DI).
    private static readonly IPropertyPathProvider DefaultPathProvider = new ReflectionPropertyPathProvider();

    private readonly IPropertyPathProvider _pathProvider;

    public SortBuilder() : this(DefaultPathProvider)
    {
    }

    public SortBuilder(IPropertyPathProvider pathProvider)
    {
        ArgumentNullException.ThrowIfNull(pathProvider);
        _pathProvider = pathProvider;
    }

    /// <remarks>
    /// Sem <c>sort</c> do cliente, aplica a ordenação padrão configurada (<c>DefaultSort(...)</c>) ou,
    /// se não houver, o fallback <c>OrderBy(x =&gt; 0)</c>. O fallback existe para que
    /// <c>Skip</c>/<c>Take</c> sempre recebam uma consulta ordenada — não o remova.
    /// </remarks>
    public IOrderedQueryable<T> ApplySort<T>(IQueryable<T> query, string? sortFields)
    {
        IReadOnlyList<SortKey> keys = ResolveSortKeys<T>(sortFields);
        if (keys.Count == 0)
            return query.OrderBy(x => 0);

        return ApplyKeys(query, keys);
    }

    /// <summary>
    /// Resolve <paramref name="sortFields"/> (<c>"campo,-campo"</c>) nas chaves de ordenação, na mesma
    /// ordem de resolução de <see cref="ApplySort{T}"/>: expressão de <c>ForSort</c> &gt; alias mapeado &gt;
    /// automático. Sem <paramref name="sortFields"/>, devolve a ordenação padrão configurada
    /// (<c>DefaultSort</c>) — lista vazia se não houver nenhuma.
    /// </summary>
    public IReadOnlyList<SortKey> ResolveSortKeys<T>(string? sortFields)
    {
        if (string.IsNullOrWhiteSpace(sortFields))
            return _pathProvider.GetDefaultSort<T>();

        string[] fields = sortFields.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        ParameterExpression parameter = Expression.Parameter(typeof(T), "x");

        IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> properties = _pathProvider.GetPaths<T>(QueryableUsage.Sort);
        IReadOnlyDictionary<string, LambdaExpression> sortExpressions = _pathProvider.GetSortExpressions<T>();

        var keys = new List<SortKey>(fields.Length);
        foreach (string field in fields)
        {
            bool isDescending = field.StartsWith('-');
            string propertyName = field.TrimStart('-');

            if (sortExpressions.TryGetValue(propertyName, out LambdaExpression? expressaoConfigurada))
            {
                // Alias de ForSort(...).As(...): a LambdaExpression configurada é usada como veio
                // (sem Expression.Property), preservando o parâmetro original.
                keys.Add(new SortKey(expressaoConfigurada, isDescending));
                continue;
            }

            if (!properties.TryGetValue(propertyName, out IReadOnlyList<PropertyInfo>? path))
                throw QueryableErrors.Create(QueryableErrorCodes.FieldNotSortable, $"Campo de ordenação '{propertyName}' não encontrado.", propertyName);

            // Mesma guarda de FilterBuilder.CompileCondition (issue #2): sem ela, OrderBy<T, List<X>>
            // falha na reflexão/tradução com erro obscuro.
            if (PathExtension.IsCollectionType(path[^1].PropertyType))
                throw QueryableErrors.Create(QueryableErrorCodes.CollectionNotScalar, PathExtension.CollectionNotScalarMessage(propertyName, "ordenação"), propertyName);

            Expression member = path.Aggregate<PropertyInfo, Expression>(parameter, Expression.Property);
            keys.Add(new SortKey(Expression.Lambda(member, parameter), isDescending));
        }

        return keys;
    }

    internal static IOrderedQueryable<T> ApplyKeys<T>(IQueryable<T> query, IReadOnlyList<SortKey> keys)
    {
        IOrderedQueryable<T>? ordered = null;
        for (int i = 0; i < keys.Count; i++)
        {
            SortKey key = keys[i];
            string method = i == 0
                ? (key.Descending ? "OrderByDescending" : "OrderBy")
                : (key.Descending ? "ThenByDescending" : "ThenBy");

            ordered = InvokeOrderMethod(i == 0 ? query : ordered!, key.KeySelector, key.KeySelector.ReturnType, method);
        }

        return ordered!;
    }

    private static IOrderedQueryable<T> InvokeOrderMethod<T>(
        IQueryable<T> source,
        LambdaExpression lambda,
        Type keyType,
        string method)
    {
        MethodInfo generic = OrderMethods[method].MakeGenericMethod(typeof(T), keyType);
        MethodCallExpression call = Expression.Call(generic, source.Expression, Expression.Quote(lambda));

        return (IOrderedQueryable<T>)source.Provider.CreateQuery<T>(call);
    }

    private static readonly Dictionary<string, MethodInfo> OrderMethods =
        new[] { "OrderBy", "OrderByDescending", "ThenBy", "ThenByDescending" }
            .ToDictionary(
                name => name,
                name => typeof(System.Linq.Queryable).GetMethods()
                                                     .First(m => m.Name == name && m.GetParameters().Length == 2));
}