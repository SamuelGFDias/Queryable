using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;

namespace Queryable.DynamicFilter.Core;

public class QuerySpec<T>
{
    private int _page = 1;
    private int _pageSize = 10;
    public Dictionary<string, string> Filters { get; set; } = new();

    /// <summary>
    /// Árvore de filtro composto opcional (OR, agrupamento, NOT), normalmente populada a partir
    /// da porta JSON via <see cref="FilterNodeJsonConverter"/>. Valor padrão: <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Regra de combinação com <see cref="Filters"/> (aplicada por
    /// <see cref="Queryable.DynamicFilter.Core.QuerySpecApplier"/>): se <see cref="Filter"/> for <c>null</c>, o
    /// comportamento é idêntico ao atual — só <see cref="Filters"/> é considerado. Se ambos
    /// estiverem preenchidos, o predicado final é <c>AND(Filters, Filter)</c> — os dois conjuntos
    /// de condições se combinam por <c>AND</c>, nunca um sobrescreve o outro.
    /// </remarks>
    public FilterNode? Filter { get; set; }

    public string? Sort { get; set; }

    /// <summary>
    /// Número da página, começando em 1. Valor padrão: <c>1</c>.
    /// </summary>
    /// <remarks>
    /// Atribuições menores ou iguais a zero são <b>descartadas em silêncio</b>: o valor anterior é
    /// mantido, nenhuma exceção é lançada. Decisão de design (clamp de paginação), não um
    /// descuido — <c>?page=0</c> e <c>?page=-5</c> devolvem a página 1 com status 200. Não
    /// revalide isso na borda.
    /// </remarks>
    public int Page
    {
        get => _page;
        set => _page = value > 0 ? value : _page;
    }

    /// <summary>
    /// Quantidade de itens por página. Valor padrão: <c>10</c>.
    /// </summary>
    /// <remarks>
    /// Atribuições menores ou iguais a zero são <b>descartadas em silêncio</b>, como em
    /// <see cref="Page"/>. O teto superior não é aplicado pelo setter: é
    /// <see cref="FilterLimits.MaxPageSize"/>, verificado pelos pontos de entrada que resolvem
    /// <see cref="FilterLimits"/> (<c>QuerySpecModelBinder&lt;T&gt;.BuildSpec</c>,
    /// <c>RequestQueryExtensions.ToQuerySpec&lt;T&gt;</c>, <c>PagedQueryService</c>), lançando
    /// <see cref="FilterLimitExceededException"/> quando excedido. Um <see cref="QuerySpec{T}"/>
    /// montado à mão e aplicado direto por <c>IQuerySpecApplier</c> não passa por essa checagem.
    /// </remarks>
    public int PageSize
    {
        get => _pageSize;
        set => _pageSize = value > 0 ? value : _pageSize;
    }

    public bool SkipTotalCount { get; set; }

    /// <summary>
    /// Cursor opaco da paginação por cursor (keyset): o <c>NextCursor</c> devolvido pela página
    /// anterior. Só é usado pela paginação por cursor (<c>ApplyFilterKeysetAsync</c> /
    /// <see cref="KeysetPagination"/>); a paginação por número de página o ignora.
    /// Na query string, chave reservada <c>after</c>. Valor padrão: <c>null</c> (primeira página).
    /// </summary>
    public string? After { get; set; }

    /// <summary>
    /// Binding para <b>Minimal API</b>: com este método, um parâmetro <c>QuerySpec&lt;T&gt;</c> num
    /// endpoint (<c>app.MapGet("/produtos", (QuerySpec&lt;Produto&gt; spec) =&gt; ...)</c>) é montado da
    /// query string automaticamente, com a mesma regra do model binder do MVC
    /// (<see cref="QuerySpecModelBinder{T}.BuildSpec"/>) e os <see cref="FilterLimits"/> registrados
    /// no DI (ou <see cref="FilterLimits.Default"/>).
    /// </summary>
    /// <remarks>
    /// Erro de sintaxe em <c>filter=</c> ou limite excedido devolve <c>null</c>, e o Minimal API
    /// responde <c>400</c> por parâmetro obrigatório ausente; a mensagem do erro fica em
    /// <c>HttpContext.Items["Queryable.BindError"]</c>. Declare o parâmetro como
    /// <c>QuerySpec&lt;T&gt;?</c> se preferir tratar o <c>null</c> você mesmo.
    /// </remarks>
    public static ValueTask<QuerySpec<T>?> BindAsync(HttpContext context, ParameterInfo parameter)
    {
        ArgumentNullException.ThrowIfNull(context);

        FilterLimits limits = context.RequestServices?.GetService<FilterLimits>() ?? FilterLimits.Default;

        try
        {
            return ValueTask.FromResult<QuerySpec<T>?>(QuerySpecModelBinder<T>.BuildSpec(context.Request.Query, limits));
        }
        catch (Exception ex) when (ex is FilterExpressionSyntaxException or FilterLimitExceededException)
        {
            context.Items[BindErrorKey] = ex.Message;
            return ValueTask.FromResult<QuerySpec<T>?>(null);
        }
    }

    /// <summary>Chave de <c>HttpContext.Items</c> com a mensagem do erro de binding (ver <see cref="BindAsync"/>).</summary>
    public const string BindErrorKey = "Queryable.BindError";
}
