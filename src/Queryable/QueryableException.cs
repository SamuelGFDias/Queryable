namespace Queryable.DynamicFilter;

/// <summary>
/// Base de todo erro de <b>entrada do cliente</b> lançado pela biblioteca (filtro, ordenação,
/// paginação, sintaxe, limites): campo inexistente, valor que não converte, expressão mal formada,
/// limite excedido. Deriva de <see cref="ArgumentException"/> — quem já trata
/// <c>catch (ArgumentException)</c> continua funcionando — e acrescenta um <see cref="ErrorCode"/>
/// estável (ver <see cref="QueryableErrorCodes"/>) e o <see cref="Field"/> envolvido, quando houver.
/// </summary>
/// <remarks>
/// Na borda HTTP, trate como <c>400 Bad Request</c>. O <see cref="ErrorCode"/> não muda entre versões
/// nem com o idioma da mensagem, então serve para o cliente decidir o que mostrar ou traduzir.
/// </remarks>
public class QueryableException : ArgumentException
{
    public QueryableException(string errorCode, string message, string? field = null, Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        Field = field;
    }

    /// <summary>Código estável do erro; um dos valores de <see cref="QueryableErrorCodes"/>.</summary>
    public string ErrorCode { get; }

    /// <summary>Campo (alias) envolvido no erro, quando o erro é sobre um campo específico.</summary>
    public string? Field { get; }
}

/// <summary>Códigos estáveis de <see cref="QueryableException.ErrorCode"/>.</summary>
public static class QueryableErrorCodes
{
    /// <summary>O campo não existe ou não é filtrável.</summary>
    public const string FieldNotFilterable = "field_not_filterable";

    /// <summary>O campo não existe ou não é ordenável.</summary>
    public const string FieldNotSortable = "field_not_sortable";

    /// <summary>O campo é uma coleção e não pode ser usado como escalar.</summary>
    public const string CollectionNotScalar = "collection_not_scalar";

    /// <summary>O valor não converte para o tipo do campo (inclui enum fora do domínio e <c>null</c> em campo não anulável).</summary>
    public const string InvalidValue = "invalid_value";

    /// <summary>O formato de <c>QueryFilter</c> (pares <c>chave=valor</c>) é inválido.</summary>
    public const string InvalidQueryFilter = "invalid_query_filter";

    /// <summary>Erro de sintaxe na mini-linguagem de filtros (<c>filter=</c>).</summary>
    public const string FilterSyntax = "filter_syntax";

    /// <summary>Um limite de <c>FilterLimits</c> foi excedido.</summary>
    public const string LimitExceeded = "limit_exceeded";

    /// <summary>A página pedida está fora do intervalo suportado.</summary>
    public const string PageOutOfRange = "page_out_of_range";
}

/// <summary>
/// Leitura do código de erro e do campo de qualquer exceção de entrada lançada pela biblioteca.
/// </summary>
/// <remarks>
/// Na linha 10.x, por compatibilidade, os erros de campo, valor, <c>QueryFilter</c> e paginação
/// continuam sendo <see cref="ArgumentException"/> exatos (quem testa com
/// <c>Assert.Throws&lt;ArgumentException&gt;</c> não quebra), com o código e o campo guardados em
/// <see cref="Exception.Data"/>. Só os erros de sintaxe e de limite já são <see cref="QueryableException"/>.
/// Estes métodos leem os dois formatos, então o código de quem os usa não muda na 11.0, quando
/// todos passam a ser <see cref="QueryableException"/>.
/// </remarks>
public static class QueryableExceptionExtensions
{
    internal const string ErrorCodeKey = "Queryable.ErrorCode";
    internal const string FieldKey = "Queryable.Field";

    /// <summary>
    /// Código estável do erro (<see cref="QueryableErrorCodes"/>), ou <c>null</c> se a exceção não
    /// veio da validação de entrada da biblioteca.
    /// </summary>
    public static string? GetQueryableErrorCode(this Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is QueryableException q ? q.ErrorCode : exception.Data[ErrorCodeKey] as string;
    }

    /// <summary>Campo (alias) envolvido no erro, quando houver.</summary>
    public static string? GetQueryableField(this Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception is QueryableException q ? q.Field : exception.Data[FieldKey] as string;
    }
}

/// <summary>
/// Ponto único de criação dos erros de entrada. Na 10.x devolve <see cref="ArgumentException"/>
/// com código e campo em <see cref="Exception.Data"/>; na 11.0 passa a devolver
/// <see cref="QueryableException"/> — a troca acontece só aqui.
/// </summary>
internal static class QueryableErrors
{
    internal static ArgumentException Create(string errorCode, string message, string? field = null, Exception? innerException = null)
    {
        var exception = new ArgumentException(message, innerException);
        exception.Data[QueryableExceptionExtensions.ErrorCodeKey] = errorCode;
        if (field is not null)
            exception.Data[QueryableExceptionExtensions.FieldKey] = field;

        return exception;
    }
}
