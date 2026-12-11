namespace Queryable.DynamicFilter.Configuration;

/// <summary>
/// O que fica filtrável/ordenável <b>sem configuração explícita</b> (<c>For(...)</c>) para um tipo.
/// </summary>
public enum QueryableExposure
{
    /// <summary>
    /// Padrão desde a 11.0: só as propriedades escalares públicas da raiz do tipo (números, texto,
    /// datas, <c>bool</c>, <c>Guid</c>, enums e os anuláveis deles). Navegações (<c>categoria.nome</c>)
    /// e coleções só entram com <c>For(...)</c> ou com <see cref="All"/>.
    /// </summary>
    RootScalars = 0,

    /// <summary>
    /// Comportamento da 10.x: toda propriedade pública, inclusive navegações aninhadas (até 5 níveis)
    /// e coleções, é endereçável.
    /// </summary>
    All = 1,
}
