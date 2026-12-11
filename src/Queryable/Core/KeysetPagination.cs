using System.Buffers.Text;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Configuration;

namespace Queryable.DynamicFilter.Core;

/// <summary>
/// Paginação por cursor (keyset): em vez de <c>Skip(n)</c>, a próxima página começa
/// <b>depois do último item</b> da página anterior, com um <c>WHERE</c> sobre as chaves de
/// ordenação. O custo não cresce com a profundidade da página e itens inseridos/removidos entre
/// as requisições não fazem a listagem pular ou repetir linhas.
/// </summary>
/// <remarks>
/// <para>
/// O cursor é opaco para o cliente: um JSON com os valores das chaves de ordenação do último item,
/// em base64url. Ele não é assinado — não guarde nele nada que o cliente não possa ver ou forjar.
/// Um cursor forjado só desloca o ponto de partida da listagem, sobre o mesmo filtro.
/// </para>
/// <para>
/// <b>A ordenação precisa terminar numa chave única</b> (ex.: <c>sort=-criadoEm,id</c>), senão
/// linhas com o mesmo valor na fronteira entre páginas podem ser puladas. As chaves também não
/// podem ser nulas; uma linha com chave nula na fronteira gera erro de cursor.
/// </para>
/// <para>
/// Tipos de chave aceitos: <c>string</c> (comparado com <c>string.Compare</c>, que o EF Core
/// traduz para <c>&gt;</c>/<c>&lt;</c>), enums e qualquer tipo com operador <c>&gt;</c> (números,
/// <c>bool</c>, <c>DateTime</c>, <c>DateTimeOffset</c>, <c>DateOnly</c>, <c>TimeOnly</c>, <c>TimeSpan</c>).
/// </para>
/// </remarks>
public static class KeysetPagination
{
    private static readonly MethodInfo StringCompare =
        typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;

    /// <summary>
    /// Filtra <paramref name="query"/> para começar depois de <paramref name="after"/> (se houver) e
    /// a ordena por <paramref name="keys"/>. Não aplica <c>Take</c>: busque <c>pageSize + 1</c>
    /// itens para saber se existe próxima página.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Cursor inválido (malformado ou com número de chaves diferente de <paramref name="keys"/>) —
    /// código <see cref="QueryableErrorCodes.InvalidValue"/>, campo <c>after</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="keys"/> vazio, ou uma chave de tipo sem comparação de ordem.
    /// </exception>
    public static IOrderedQueryable<T> Apply<T>(IQueryable<T> query, IReadOnlyList<SortKey> keys, string? after)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(keys);

        if (keys.Count == 0)
            throw new InvalidOperationException(
                "Paginação por cursor exige ordenação: informe 'sort' ou configure DefaultSort(...) para o tipo.");

        if (!string.IsNullOrWhiteSpace(after))
        {
            object?[] values = DecodeCursor(after, keys);
            query = query.Where(BuildAfterPredicate<T>(keys, values));
        }

        return SortBuilder.ApplyKeys(query, keys);
    }

    /// <summary>
    /// Monta o cursor que aponta para depois do item cujos valores de chave são
    /// <paramref name="keyValues"/> (na ordem das chaves de ordenação).
    /// </summary>
    public static string EncodeCursor(IReadOnlyList<object?> keyValues)
    {
        ArgumentNullException.ThrowIfNull(keyValues);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(keyValues);
        return Base64Url.EncodeToString(json);
    }

    /// <summary>
    /// Expressão que lê os valores das chaves de um item, para projetar junto com o DTO e montar o
    /// cursor do último item sem uma segunda consulta: <c>x =&gt; new object[] { k1(x), k2(x) }</c>.
    /// </summary>
    public static Expression<Func<T, object?[]>> KeyValuesSelector<T>(IReadOnlyList<SortKey> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        ParameterExpression parameter = Expression.Parameter(typeof(T), "x");
        IEnumerable<Expression> items = keys.Select(k =>
            (Expression)Expression.Convert(Rebind(k.KeySelector, parameter), typeof(object)));

        return Expression.Lambda<Func<T, object?[]>>(Expression.NewArrayInit(typeof(object), items), parameter);
    }

    private static object?[] DecodeCursor(string cursor, IReadOnlyList<SortKey> keys)
    {
        try
        {
            byte[] json = Base64Url.DecodeFromChars(cursor);
            using JsonDocument doc = JsonDocument.Parse(json);

            if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() != keys.Count)
                throw InvalidCursor(null);

            var values = new object?[keys.Count];
            int i = 0;
            foreach (JsonElement element in doc.RootElement.EnumerateArray())
            {
                Type keyType = keys[i].KeySelector.ReturnType;
                object? value = element.Deserialize(keyType);
                if (value is null)
                    throw InvalidCursor(null);
                values[i++] = value;
            }

            return values;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or NotSupportedException or InvalidOperationException)
        {
            throw InvalidCursor(ex);
        }
    }

    private static ArgumentException InvalidCursor(Exception? inner) =>
        QueryableErrors.Create(QueryableErrorCodes.InvalidValue, "Cursor de paginação ('after') inválido.", "after", inner);

    /// <summary>
    /// <c>(k1 &gt; v1) OR (k1 == v1 AND k2 &gt; v2) OR ...</c>, com <c>&lt;</c> nas chaves decrescentes.
    /// </summary>
    private static Expression<Func<T, bool>> BuildAfterPredicate<T>(IReadOnlyList<SortKey> keys, object?[] values)
    {
        ParameterExpression parameter = Expression.Parameter(typeof(T), "x");
        Expression? result = null;
        Expression? equalPrefix = null;

        for (int i = 0; i < keys.Count; i++)
        {
            Expression member = Rebind(keys[i].KeySelector, parameter);
            Expression value = FilterBuilder.Parameterize(values[i], member.Type);

            Expression term = Compare(member, value, keys[i].Descending);
            if (equalPrefix is not null)
                term = Expression.AndAlso(equalPrefix, term);

            result = result is null ? term : Expression.OrElse(result, term);

            Expression equal = Expression.Equal(member, value);
            equalPrefix = equalPrefix is null ? equal : Expression.AndAlso(equalPrefix, equal);
        }

        return Expression.Lambda<Func<T, bool>>(result!, parameter);
    }

    private static Expression Compare(Expression member, Expression value, bool descending)
    {
        if (member.Type == typeof(string))
        {
            Expression call = Expression.Call(StringCompare, member, value);
            Expression zero = Expression.Constant(0);
            return descending ? Expression.LessThan(call, zero) : Expression.GreaterThan(call, zero);
        }

        if (member.Type == typeof(bool))
        {
            // false < true: "depois de v" crescente é (!v && x); decrescente é (v && !x).
            return descending
                ? Expression.AndAlso(value, Expression.Not(member))
                : Expression.AndAlso(Expression.Not(value), member);
        }

        Type underlying = Nullable.GetUnderlyingType(member.Type) ?? member.Type;
        if (underlying.IsEnum)
        {
            Type numeric = Enum.GetUnderlyingType(underlying);
            if (member.Type != underlying)
                numeric = typeof(Nullable<>).MakeGenericType(numeric);
            member = Expression.Convert(member, numeric);
            value = Expression.Convert(value, numeric);
        }

        try
        {
            return descending ? Expression.LessThan(member, value) : Expression.GreaterThan(member, value);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException(
                $"Chave de ordenação do tipo '{member.Type.Name}' não suporta paginação por cursor (sem comparação de ordem).", ex);
        }
    }

    private static Expression Rebind(LambdaExpression lambda, ParameterExpression parameter) =>
        new ParameterReplacer(lambda.Parameters[0], parameter).Visit(lambda.Body);

    private sealed class ParameterReplacer(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}

/// <summary>
/// Uma página da paginação por cursor.
/// </summary>
/// <typeparam name="T">Tipo dos itens.</typeparam>
public sealed class KeysetPage<T>
{
    /// <summary>Itens da página, no máximo <c>PageSize</c>.</summary>
    public required IReadOnlyList<T> Items { get; init; }

    /// <summary>
    /// Cursor para pedir a próxima página (passe em <c>after</c>); <c>null</c> quando não há próxima.
    /// </summary>
    public string? NextCursor { get; init; }

    /// <summary>Se existe próxima página.</summary>
    public bool HasNext => NextCursor is not null;

    /// <summary>Tamanho de página usado.</summary>
    public int PageSize { get; init; }
}
