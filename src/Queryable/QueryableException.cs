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

    /// <summary>O operador não se aplica ao tipo do campo (ex.: <c>contains</c> num número, <c>isnull</c> num campo não anulável).</summary>
    public const string OperatorNotSupported = "operator_not_supported";
}

/// <summary>
/// Leitura do código de erro e do campo de qualquer exceção de entrada lançada pela biblioteca.
/// </summary>
/// <remarks>
/// Desde a 11.0 todo erro de entrada é <see cref="QueryableException"/>, então
/// <see cref="QueryableException.ErrorCode"/> serve diretamente. Estes métodos continuam para quem
/// escreveu o tratamento na 10.x (quando parte dos erros era <see cref="ArgumentException"/> com o
/// código em <see cref="Exception.Data"/>) e leem os dois formatos.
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

/// <summary>Ponto único de criação dos erros de entrada.</summary>
internal static class QueryableErrors
{
    internal static QueryableException Create(string errorCode, string message, string? field = null, Exception? innerException = null) =>
        new(errorCode, message, field, innerException);
}
