namespace Queryable.DynamicFilter.Core;

/// <summary>Metadados de uma página de resultado paginado por número de página.</summary>
public sealed record PageMeta
{
    private readonly bool? _hasNext;

    /// <summary>Número da página, começando em 1.</summary>
    public int Page { get; init; }

    /// <summary>Tamanho da página.</summary>
    public int PageSize { get; init; }

    /// <summary>
    /// Total de itens do conjunto filtrado (antes da paginação). <c>0</c> quando a contagem foi
    /// omitida (<c>SkipTotalCount</c>). <c>long</c> desde a 11.0, para tabelas acima de
    /// <see cref="int.MaxValue"/> linhas (<c>LongCountAsync</c>).
    /// </summary>
    public long TotalCount { get; init; }

    /// <summary>Total de páginas, calculado de <see cref="TotalCount"/> e <see cref="PageSize"/>.</summary>
    public long TotalPages => PageSize == 0 ? 0 : (TotalCount + PageSize - 1) / PageSize;

    /// <summary>Se existe página anterior.</summary>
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
