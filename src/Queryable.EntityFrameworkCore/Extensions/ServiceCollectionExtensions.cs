using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;
using Queryable.DynamicFilter.EntityFrameworkCore.Services;
using Queryable.DynamicFilter.Extensions;

namespace Queryable.DynamicFilter.EntityFrameworkCore.Extensions;

/// <summary>
/// Extensões de <see cref="IServiceCollection"/> para registrar os serviços
/// da integração Queryable.DynamicFilter.EntityFrameworkCore.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registra os serviços do núcleo (via <c>AddQueryableDynamicFilter</c>) e, como
    /// serviço <c>Scoped</c>, a implementação padrão de <see cref="IPagedQueryService"/>.
    /// O registro é idempotente: chamadas repetidas não sobrescrevem registros já existentes.
    /// </summary>
    /// <param name="services">A coleção de serviços onde os serviços serão registrados.</param>
    /// <returns>A própria <paramref name="services"/>, para permitir encadeamento.</returns>
    /// <exception cref="ArgumentNullException">Quando <paramref name="services"/> é <c>null</c>.</exception>
    public static IServiceCollection AddQueryableDynamicFilterEfCore(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddQueryableDynamicFilter();
        services.TryAddScoped<IPagedQueryService, PagedQueryService>();

        return services;
    }

    /// <summary>
    /// Igual a <see cref="AddQueryableDynamicFilterEfCore(IServiceCollection)"/>, mas registrando
    /// <see cref="Queryable.DynamicFilter.Filtering.FilterLimits"/> configurados. Dispensa a ordem de chamadas
    /// que antes era obrigatória (<c>AddQueryableDynamicFilter(limits =&gt; ...)</c> antes de
    /// <c>AddQueryableDynamicFilterEfCore()</c>).
    /// </summary>
    public static IServiceCollection AddQueryableDynamicFilterEfCore(
        this IServiceCollection services,
        Action<Queryable.DynamicFilter.Filtering.FilterLimits> configureLimits)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configureLimits);

        services.AddQueryableDynamicFilter(configureLimits);
        return services.AddQueryableDynamicFilterEfCore();
    }
}
