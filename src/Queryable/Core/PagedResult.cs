namespace Queryable.DynamicFilter.Core;

/// <summary>Uma página de resultado paginado por número de página.</summary>
/// <typeparam name="T">Tipo dos itens.</typeparam>
/// <remarks>
/// Imutável desde a 11.0 (<c>record</c> com <c>init</c>). A igualdade de <c>record</c> compara
/// <see cref="Items"/> por referência, não item a item.
/// </remarks>
public sealed record PagedResult<T>
{
    /// <summary>Itens da página.</summary>
    public IReadOnlyList<T> Items { get; init; } = [];

    /// <summary>Metadados de paginação.</summary>
    public PageMeta Meta { get; init; } = new();
}
