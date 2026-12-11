using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;
using Queryable.DynamicFilter.Interfaces;

namespace Queryable.DynamicFilter.Builders
{
    public class FilterBuilder : IFilterBuilder
    {
        // Instância padrão compartilhada, usada pelo construtor sem parâmetros, para que o
        // cache do provider também valha para consumidores que instanciam FilterBuilder
        // diretamente (fora do container de DI).
        private static readonly IPropertyPathProvider DefaultPathProvider = new ReflectionPropertyPathProvider();

        private readonly IPropertyPathProvider _pathProvider;

        public FilterBuilder() : this(DefaultPathProvider)
        {
        }

        public FilterBuilder(IPropertyPathProvider pathProvider)
        {
            ArgumentNullException.ThrowIfNull(pathProvider);
            _pathProvider = pathProvider;
        }

        public Expression<Func<T, bool>> BuildPredicate<T>(IDictionary<string, string> queryParams)
        {
            ParameterExpression parameter = Expression.Parameter(typeof(T), "x");

            // Mapeia alias para cadeia de propriedades (path)
            IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> properties = _pathProvider.GetPaths<T>(QueryableUsage.Filter);

            FilterNode tree = ToFilterTree(queryParams);
            Expression body = Compile(tree, parameter, properties);

            return Expression.Lambda<Func<T, bool>>(body, parameter);
        }

        public Expression<Func<T, bool>> BuildPredicate<T>(FilterNode filter)
        {
            ArgumentNullException.ThrowIfNull(filter);

            ParameterExpression parameter = Expression.Parameter(typeof(T), "x");
            IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> properties = _pathProvider.GetPaths<T>(QueryableUsage.Filter);

            Expression body = Compile(filter, parameter, properties);

            return Expression.Lambda<Func<T, bool>>(body, parameter);
        }

        /// <summary>
        /// Combina o dicionário legado com uma árvore de filtro composto opcional. Quando
        /// <paramref name="filter"/> é <c>null</c>, delega para
        /// <see cref="BuildPredicate{T}(IDictionary{string,string})"/> (comportamento idêntico ao
        /// atual). Quando preenchido, envolve os dois em
        /// <c>FilterGroup(And, [adaptador(queryParams), filter])</c> antes de compilar — os dois
        /// conjuntos de condições se combinam por <c>AND</c>, nunca um sobrescreve o outro. O
        /// adaptador do dicionário legado produz um grupo AND vazio quando <paramref name="queryParams"/>
        /// está vazio, que compila para um predicado sempre verdadeiro — logo o AND com ele é
        /// inofensivo.
        /// </summary>
        public Expression<Func<T, bool>> BuildPredicate<T>(IDictionary<string, string> queryParams, FilterNode? filter)
        {
            if (filter is null)
                return BuildPredicate<T>(queryParams);

            ParameterExpression parameter = Expression.Parameter(typeof(T), "x");
            IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> properties = _pathProvider.GetPaths<T>(QueryableUsage.Filter);

            FilterNode tree = new FilterGroup(FilterLogic.And, [ToFilterTree(queryParams), filter]);
            Expression body = Compile(tree, parameter, properties);

            return Expression.Lambda<Func<T, bool>>(body, parameter);
        }

        /// <summary>
        /// Adaptador legado: traduz o dicionário <c>campo__operador=valor</c> em uma árvore
        /// <see cref="FilterGroup"/> combinada por <see cref="FilterLogic.And"/> — cada entrada
        /// do dicionário vira uma <see cref="FilterCondition"/> folha. Dicionário vazio produz
        /// um grupo AND sem filhos, que <see cref="Compile"/> resolve para um predicado sempre
        /// verdadeiro (mesmo comportamento do código anterior a esta árvore).
        /// </summary>
        private static FilterGroup ToFilterTree(IDictionary<string, string> queryParams)
        {
            List<FilterNode> children = queryParams
                .Select(kv =>
                {
                    var (field, op) = ParseKey(kv.Key);
                    return (FilterNode)new FilterCondition(field, op, kv.Value);
                })
                .ToList();

            return new FilterGroup(FilterLogic.And, children);
        }

        /// <summary>
        /// Compilador recursivo <see cref="FilterNode"/> → <see cref="Expression"/>. Ponto único
        /// de tradução para os três formatos de entrada (dicionário legado, e futuramente
        /// mini-linguagem e JSON): todos produzem uma árvore que passa por aqui.
        /// </summary>
        private Expression Compile(
            FilterNode node,
            ParameterExpression parameter,
            IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> properties)
        {
            switch (node)
            {
                case FilterCondition condition:
                    return CompileCondition(condition, parameter, properties);

                case FilterNot not:
                    return Expression.Not(Compile(not.Inner, parameter, properties));

                case FilterQuantifier quantifier:
                    return CompileQuantifier(quantifier, parameter, properties);

                case FilterGroup { Logic: FilterLogic.And } group:
                    // Grupo AND vazio ⇒ predicado sempre verdadeiro (mesmo comportamento do
                    // dicionário vazio no código anterior a esta árvore).
                    return group.Children.Count == 0
                        ? Expression.Constant(true)
                        : group.Children
                            .Select(child => Compile(child, parameter, properties))
                            .Aggregate(Expression.AndAlso);

                case FilterGroup { Logic: FilterLogic.Or } group:
                    // Grupo OR vazio ⇒ predicado sempre falso: nenhuma condição para ser
                    // verdadeira em uma disjunção é logicamente falso (elemento neutro de OR).
                    // Decisão de design da Etapa 2 — a proposta não define isso explicitamente.
                    return group.Children.Count == 0
                        ? Expression.Constant(false)
                        : group.Children
                            .Select(child => Compile(child, parameter, properties))
                            .Aggregate(Expression.OrElse);

                default:
                    throw new NotSupportedException($"Tipo de nó '{node.GetType().Name}' não suportado.");
            }
        }

        /// <summary>
        /// <c>colecao any (inner)</c> / <c>colecao all (inner)</c> → <c>Enumerable.Any/All(x.Colecao, item =&gt; inner)</c>.
        /// Os campos de <c>inner</c> são resolvidos no mapa do <b>tipo do item</b> (com a configuração
        /// fluente desse tipo), com um <see cref="ParameterExpression"/> novo — por isso aninhar
        /// quantificadores é só recursão.
        /// </summary>
        private Expression CompileQuantifier(
            FilterQuantifier quantifier,
            ParameterExpression parameter,
            IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> properties)
        {
            string field = quantifier.Collection;
            if (!properties.TryGetValue(field, out IReadOnlyList<PropertyInfo>? path))
                throw QueryableErrors.Create(QueryableErrorCodes.FieldNotFilterable, $"Campo '{field}' não é pesquisável.", field);

            Type collectionType = path[^1].PropertyType;
            Type? itemType = PathExtension.IsCollectionType(collectionType) ? ItemTypeOf(collectionType) : null;
            if (itemType is null)
                throw QueryableErrors.Create(
                    QueryableErrorCodes.InvalidValue,
                    $"Campo '{field}' não é uma coleção; 'any'/'all' só se aplicam a coleções.", field);

            if (quantifier.Kind == FilterQuantifierKind.All && quantifier.Inner is null)
                throw QueryableErrors.Create(
                    QueryableErrorCodes.InvalidValue, $"'all' sobre '{field}' exige uma condição.", field);

            Expression collection = path.Aggregate<PropertyInfo, Expression>(parameter, Expression.Property);
            ParameterExpression item = Expression.Parameter(itemType, "item");

            MethodInfo method = (quantifier.Kind == FilterQuantifierKind.Any ? EnumerableAnyWithPredicate : EnumerableAll)
                .MakeGenericMethod(itemType);

            if (quantifier.Inner is null)
                return Expression.Call(EnumerableAny.MakeGenericMethod(itemType), collection);

            IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> itemProperties =
                _pathProvider.GetPathsForType(itemType, QueryableUsage.Filter);
            Expression body = Compile(quantifier.Inner, item, itemProperties);

            return Expression.Call(method, collection, Expression.Lambda(body, item));
        }

        private static Type? ItemTypeOf(Type collectionType)
        {
            if (collectionType.IsArray)
                return collectionType.GetElementType();

            Type? enumerable = collectionType.IsGenericType && collectionType.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? collectionType
                : collectionType.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));

            return enumerable?.GetGenericArguments()[0];
        }

        private static readonly MethodInfo EnumerableAny =
            typeof(Enumerable).GetMethods().First(m => m.Name == nameof(Enumerable.Any) && m.GetParameters().Length == 1);

        private static readonly MethodInfo EnumerableAnyWithPredicate =
            typeof(Enumerable).GetMethods().First(m => m.Name == nameof(Enumerable.Any) && m.GetParameters().Length == 2);

        private static readonly MethodInfo EnumerableAll =
            typeof(Enumerable).GetMethods().First(m => m.Name == nameof(Enumerable.All) && m.GetParameters().Length == 2);

        private static Expression CompileCondition(
            FilterCondition condition,
            ParameterExpression parameter,
            IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> properties)
        {
            if (!properties.TryGetValue(condition.Field, out IReadOnlyList<PropertyInfo>? path))
                throw QueryableErrors.Create(QueryableErrorCodes.FieldNotFilterable, $"Campo '{condition.Field}' não é pesquisável.", condition.Field);

            // Coleções ficam no mapa (PathExtension não desce nelas, mas registra a propriedade),
            // então um alias como "produtos" resolve — e sem esta guarda o valor seria convertido
            // para List<T> por Convert.ChangeType, estourando InvalidCastException (500) em vez
            // de um erro de entrada claro (issue #2).
            if (PathExtension.IsCollectionType(path[^1].PropertyType))
                throw QueryableErrors.Create(QueryableErrorCodes.CollectionNotScalar, PathExtension.CollectionNotScalarMessage(condition.Field, "filtro escalar"), condition.Field);

            // Constrói MemberExpression encadeado conforme path
            Expression member = path.Aggregate<PropertyInfo, Expression>(
                parameter,
                Expression.Property);

            // Propriedade alvo para conversão e tipo
            PropertyInfo targetProp = path.Last();
            string value = condition.Value;

            string field = condition.Field;

            return condition.Operator switch
            {
                "eq"  => Expression.Equal(member, ConvertValue(value, targetProp, field)),
                "neq" => Expression.NotEqual(member, ConvertValue(value, targetProp, field)),
                "gt"  => Expression.GreaterThan(member, ConvertValue(value, targetProp, field)),
                "lt"  => Expression.LessThan(member, ConvertValue(value, targetProp, field)),
                "gte" => Expression.GreaterThanOrEqual(member, ConvertValue(value, targetProp, field)),
                "lte" => Expression.LessThanOrEqual(member, ConvertValue(value, targetProp, field)),
                "contains" when IsString(targetProp)
                    => Expression.Call(member, StringContains, ConvertValue(value, targetProp, field)),
                "startswith" when IsString(targetProp)
                    => Expression.Call(member, StringStartsWith, ConvertValue(value, targetProp, field)),
                "endswith" when IsString(targetProp)
                    => Expression.Call(member, StringEndsWith, ConvertValue(value, targetProp, field)),
                "icontains" when IsString(targetProp)
                    => CaseInsensitive(member, StringContains, value),
                "istartswith" when IsString(targetProp)
                    => CaseInsensitive(member, StringStartsWith, value),
                "iendswith" when IsString(targetProp)
                    => CaseInsensitive(member, StringEndsWith, value),
                "in"  => BuildInExpression(member, value, targetProp, field, condition.Operator),
                "nin" => Expression.Not(BuildInExpression(member, value, targetProp, field, condition.Operator)),
                "isnull" when CanBeNull(targetProp.PropertyType)
                    => ParseBool(value, field)
                        ? Expression.Equal(member, Expression.Constant(null, targetProp.PropertyType))
                        : Expression.NotEqual(member, Expression.Constant(null, targetProp.PropertyType)),
                _    => throw QueryableErrors.Create(
                    QueryableErrorCodes.OperatorNotSupported,
                    $"Operador '{condition.Operator}' não suportado para o campo '{condition.Field}' (tipo {targetProp.PropertyType.Name}).",
                    condition.Field)
            };
        }

        private static (string field, string op) ParseKey(string rawKey)
        {
            // FilterOperators.All já vem ordenado por comprimento decrescente — ver o comentário
            // da classe. Preserva o casamento de "gte" antes de "gt" no sufixo __operador.
            foreach (string op in FilterOperators.All)
            {
                if (rawKey.EndsWith($"__{op}", StringComparison.OrdinalIgnoreCase))
                    return (rawKey[..^$"__{op}".Length], op);
            }

            return (rawKey.ToLowerInvariant(), FilterOperators.Default);
        }

        /// <summary>
        /// Converte uma única string para o valor tipado correspondente ao tipo alvo.
        /// Lógica escalar compartilhada por <see cref="ConvertValue"/> e <see cref="BuildInExpression"/>.
        /// </summary>
        /// <remarks>
        /// Falha de conversão (<see cref="FormatException"/>, <see cref="InvalidCastException"/>,
        /// <see cref="OverflowException"/>) vira <see cref="ArgumentException"/> com o campo, o valor e
        /// o tipo esperado: é erro de entrada do cliente (400), não falha interna (500), e assim um
        /// único <c>catch (ArgumentException)</c> na borda HTTP cobre todos os erros de filtro.
        /// </remarks>
        private static object? ConvertScalar(string value, Type targetType, string field)
        {
            Type baseType = Nullable.GetUnderlyingType(targetType) ?? targetType;

            if (value.Equals("null", StringComparison.OrdinalIgnoreCase))
                return null;

            try
            {
                return baseType switch
                {
                    _ when baseType == typeof(Guid)           => Guid.Parse(value),
                    _ when baseType.IsEnum                    => ParseEnum(baseType, value),
                    _ when baseType == typeof(DateOnly)       => DateOnly.Parse(value, CultureInfo.InvariantCulture),
                    _ when baseType == typeof(TimeOnly)       => TimeOnly.Parse(value, CultureInfo.InvariantCulture),
                    // DateTimeOffset e TimeSpan não implementam IConvertible: Convert.ChangeType lançaria InvalidCastException.
                    _ when baseType == typeof(DateTimeOffset) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture),
                    _ when baseType == typeof(TimeSpan)       => TimeSpan.Parse(value, CultureInfo.InvariantCulture),
                    _                                         => Convert.ChangeType(value, baseType, CultureInfo.InvariantCulture)
                };
            }
            catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
            {
                throw QueryableErrors.Create(
                    QueryableErrorCodes.InvalidValue,
                    $"Valor '{value}' inválido para o campo '{field}' (tipo esperado: {baseType.Name}).", field, ex);
            }
        }

        /// <summary>
        /// Converte para enum validando que o valor está definido (issue #10): <see cref="Enum.Parse(Type, string, bool)"/>
        /// aceita qualquer forma numérica sem checar se ela corresponde a um membro, então
        /// <c>situacao__eq=999</c> vira <c>(Enum)999</c> silenciosamente, a consulta roda e devolve 200 com lista
        /// vazia em vez de um erro. Para enums <see cref="FlagsAttribute"/>, um valor composto (ex.: Read | Write)
        /// é legítimo mesmo sem ser um membro nomeado — só é rejeitado se algum bit não corresponder a nenhum membro.
        /// </summary>
        private static object ParseEnum(Type enumType, string value)
        {
            object parsed;
            try
            {
                parsed = Enum.Parse(enumType, value, ignoreCase: true);
            }
            catch (ArgumentException ex)
            {
                throw QueryableErrors.Create(QueryableErrorCodes.InvalidValue, $"Valor '{value}' não é válido para o enum '{enumType.Name}'.", innerException: ex);
            }

            if (enumType.IsDefined(typeof(FlagsAttribute), inherit: false))
            {
                ulong bits = ToUInt64(parsed);
                ulong mask = 0;
                foreach (object member in Enum.GetValues(enumType))
                    mask |= ToUInt64(member);

                if ((bits & ~mask) != 0)
                    throw QueryableErrors.Create(QueryableErrorCodes.InvalidValue, $"Valor '{value}' não é válido para o enum '{enumType.Name}'.");
            }
            else if (!Enum.IsDefined(enumType, parsed))
            {
                throw QueryableErrors.Create(QueryableErrorCodes.InvalidValue, $"Valor '{value}' não é válido para o enum '{enumType.Name}'.");
            }

            return parsed;

            static ulong ToUInt64(object enumValue)
            {
                Type underlyingType = Enum.GetUnderlyingType(enumValue.GetType());
                return underlyingType == typeof(ulong)
                    ? Convert.ToUInt64(enumValue, CultureInfo.InvariantCulture)
                    : unchecked((ulong)Convert.ToInt64(enumValue, CultureInfo.InvariantCulture));
            }
        }

        private static Expression ConvertValue(string value, PropertyInfo property, string field)
        {
            Type targetType = property.PropertyType;
            object? converted = ConvertScalar(value, targetType, field);

            if (converted is null && targetType.IsValueType && Nullable.GetUnderlyingType(targetType) is null)
                throw QueryableErrors.Create(QueryableErrorCodes.InvalidValue, $"O campo '{field}' não aceita null.", field);

            return Parameterize(converted, targetType);
        }

        /// <summary>
        /// Embrulha o valor num <see cref="ValueHolder{T}"/> e devolve o acesso à sua propriedade,
        /// em vez de um <see cref="Expression.Constant(object?, Type)"/> direto. O EF Core escreve
        /// <see cref="ConstantExpression"/> como literal no SQL, então cada valor distinto geraria um
        /// SQL novo — enchendo o cache de consultas compiladas do EF e o cache de planos do banco.
        /// Um acesso a membro sobre constante é o mesmo formato que o compilador C# gera para uma
        /// variável capturada em closure, e o EF Core o extrai como parâmetro (<c>@p</c>).
        /// </summary>
        internal static MemberExpression Parameterize(object? value, Type type)
        {
            Type holderType = typeof(ValueHolder<>).MakeGenericType(type);
            object holder = Activator.CreateInstance(holderType, value)!;

            return Expression.Property(Expression.Constant(holder, holderType), nameof(ValueHolder<object>.Value));
        }

        private static bool IsString(PropertyInfo property) => property.PropertyType == typeof(string);

        private static bool CanBeNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

        private static bool ParseBool(string value, string field) =>
            bool.TryParse(value, out bool result)
                ? result
                : throw QueryableErrors.Create(
                    QueryableErrorCodes.InvalidValue,
                    $"Valor '{value}' inválido para o operador 'isnull' do campo '{field}' (use true ou false).", field);

        /// <summary>
        /// Variante sem diferenciar maiúsculas/minúsculas: <c>member.ToLower().Op(valor.ToLowerInvariant())</c>.
        /// O EF Core traduz <c>ToLower()</c> para <c>LOWER(...)</c> em todos os providers relacionais,
        /// então o resultado não depende do collation do banco (no PostgreSQL, <c>contains</c> diferencia;
        /// no SQL Server, em geral não). Custo: <c>LOWER</c> na coluna impede uso de índice — o mesmo que
        /// <c>contains</c> já impõe com <c>LIKE '%x%'</c>.
        /// </summary>
        private static Expression CaseInsensitive(Expression member, MethodInfo method, string value)
        {
            Expression lowerMember = Expression.Call(member, StringToLower);
            return Expression.Call(lowerMember, method, Parameterize(value.ToLowerInvariant(), typeof(string)));
        }

        private static Expression BuildInExpression(Expression member, string csv, PropertyInfo property, string field, string op)
        {
            Type itemType = property.PropertyType;
            object?[] convertedValues = csv.Split(',')
                                           .Select(v => v.Trim())
                                           .Where(v => v.Length > 0)
                                           .Select(v => ConvertScalar(v, itemType, field))
                                           .ToArray();

            if (convertedValues.Length == 0)
                throw QueryableErrors.Create(QueryableErrorCodes.InvalidValue, $"Nenhum valor válido informado para o operador '{op}' do campo '{field}'.", field);

            var typedArray = Array.CreateInstance(itemType, convertedValues.Length);
            for (int i = 0; i < convertedValues.Length; i++)
                typedArray.SetValue(convertedValues[i], i);

            MethodInfo containsMethod = EnumerableContains.MakeGenericMethod(itemType);

            // Parametrizado pelo mesmo motivo de ConvertValue: o EF Core 8+ envia a lista como um
            // único parâmetro (array/JSON) em vez de inlinear cada item como literal no IN (...).
            MemberExpression arrayExpr = Parameterize(typedArray, typedArray.GetType());

            return Expression.Call(containsMethod, arrayExpr, member);
        }

        private static readonly MethodInfo StringContains =
            typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!;

        private static readonly MethodInfo StringStartsWith =
            typeof(string).GetMethod(nameof(string.StartsWith), [typeof(string)])!;

        private static readonly MethodInfo StringEndsWith =
            typeof(string).GetMethod(nameof(string.EndsWith), [typeof(string)])!;

        private static readonly MethodInfo StringToLower =
            typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;

        private static readonly MethodInfo EnumerableContains =
            typeof(Enumerable).GetMethods(BindingFlags.Static | BindingFlags.Public)
                              .First(m => m.Name == nameof(Enumerable.Contains) && m.GetParameters().Length == 2);

        /// <summary>Portador de valor para parametrização — ver <see cref="Parameterize"/>.</summary>
        private sealed class ValueHolder<TValue>(TValue value)
        {
            public TValue Value { get; } = value;
        }
    }
}