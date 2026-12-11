namespace Queryable.DynamicFilter.Core;

public class PageMeta
{
    private readonly bool? _hasNext;

    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalCount { get; init; }
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling((double)TotalCount / PageSize);
    public bool HasPrevious => Page > 1;

    /// <summary>
    /// Se existe uma próxima página. Por padrão é calculado a partir de <see cref="TotalCount"/>
    /// (<c>Page &lt; TotalPages</c>). Quando a contagem foi omitida (<c>SkipTotalCount</c>),
    /// <see cref="TotalCount"/> é 0 e esse cálculo daria sempre <c>false</c> — por isso quem
    /// monta a página pode informar o valor real, obtido buscando um item a mais que o tamanho
    /// da página (é o que <c>PagedQueryService</c> faz).
    /// </summary>
    public bool HasNext
    {
        get => _hasNext ?? Page < TotalPages;
        init => _hasNext = value;
    }
}
