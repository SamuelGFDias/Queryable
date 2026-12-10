using System.Linq.Expressions;
using System.Reflection;
using Queryable.Configuration;
using Queryable.Extensions;
using Queryable.Interfaces;

namespace Queryable.Builders;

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

    public IOrderedQueryable<T> ApplySort<T>(IQueryable<T> query, string? sortFields)
    {
        if (string.IsNullOrWhiteSpace(sortFields))
            return ApplyDefaultSort(query);

        string[] fields = sortFields.Split(',', StringSplitOptions.RemoveEmptyEntries);
        bool isFirst = true;
        IOrderedQueryable<T>? orderedQuery = null;
        ParameterExpression parameter = Expression.Parameter(typeof(T), "x");

        IReadOnlyDictionary<string, List<PropertyInfo>> properties = _pathProvider.GetPaths<T>(QueryableUsage.Sort);
        IReadOnlyDictionary<string, LambdaExpression> sortExpressions = _pathProvider.GetSortExpressions<T>();

        foreach (string field in fields)
        {
            bool isDescending = field.StartsWith('-');
            string propertyName = field.TrimStart('-');

            LambdaExpression lambda;
            Type keyType;

            if (sortExpressions.TryGetValue(propertyName, out LambdaExpression? expressaoConfigurada))
            {
                // Alias de ForSort(...).As(...): a LambdaExpression configurada é usada como veio
                // (sem Expression.Property), preservando o parâmetro original — o tipo da chave é
                // o tipo de retorno da própria expressão.
                lambda = expressaoConfigurada;
                keyType = expressaoConfigurada.ReturnType;
            }
            else
            {
                if (!properties.TryGetValue(propertyName, out List<PropertyInfo>? path))
                    throw QueryableErrors.Create(QueryableErrorCodes.FieldNotSortable, $"Campo de ordenação '{propertyName}' não encontrado.", propertyName);

                // Mesma guarda de FilterBuilder.CompileCondition (issue #2): sem ela, OrderBy<T, List<X>>
                // falha na reflexão/tradução com erro obscuro.
                if (PathExtension.IsCollectionType(path[^1].PropertyType))
                    throw QueryableErrors.Create(QueryableErrorCodes.CollectionNotScalar, PathExtension.CollectionNotScalarMessage(propertyName, "ordenação"), propertyName);

                Expression member = path.Aggregate<PropertyInfo, Expression>(
                    parameter,
                    Expression.Property);

                PropertyInfo targetProp = path.Last();
                lambda = Expression.Lambda(member, parameter);
                keyType = targetProp.PropertyType;
            }

            string method = isFirst
                                ? (isDescending ? "OrderByDescending" : "OrderBy")
                                : (isDescending ? "ThenByDescending" : "ThenBy");

            orderedQuery = InvokeOrderMethod(isFirst ? query : orderedQuery!, lambda, keyType, method);
            isFirst = false;
        }

        return orderedQuery!;
    }

    /// <summary>
    /// Aplica <c>OrderBy</c>/<c>OrderByDescending</c>/<c>ThenBy</c>/<c>ThenByDescending</c> de
    /// <see cref="System.Linq.Queryable"/> montando a <see cref="MethodCallExpression"/> diretamente
    /// e entregando ao provider, sem <c>MethodInfo.Invoke</c>. As definições genéricas dos quatro
    /// métodos são resolvidas uma única vez (<see cref="OrderMethods"/>); por requisição só sobra o
    /// <c>MakeGenericMethod</c>. O nome por extenso <see cref="System.Linq.Queryable"/> é necessário
    /// por causa do sombreamento do namespace raiz <c>Queryable</c> — ver CLAUDE.md, seção
    /// "Colisão de namespace".
    /// </summary>
    /// <summary>
    /// Sem <c>sort</c> do cliente: aplica a ordenação padrão configurada (<c>DefaultSort(...)</c>)
    /// ou, se não houver, o fallback <c>OrderBy(x =&gt; 0)</c>. O fallback existe para que
    /// <c>Skip</c>/<c>Take</c> sempre recebam uma consulta ordenada — não o remova.
    /// </summary>
    private IOrderedQueryable<T> ApplyDefaultSort<T>(IQueryable<T> query)
    {
        IReadOnlyList<DefaultSortKey> keys = _pathProvider.GetDefaultSort<T>();
        if (keys.Count == 0)
            return query.OrderBy(x => 0);

        IOrderedQueryable<T>? ordered = null;
        for (int i = 0; i < keys.Count; i++)
        {
            DefaultSortKey key = keys[i];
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