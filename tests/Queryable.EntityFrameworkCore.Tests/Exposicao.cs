using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Extensions;

namespace Queryable.EntityFrameworkCore.Tests;

/// <summary>
/// Testes escritos antes da 11.0 dependem da exposição total (navegações sem For). Com a exposição
/// segura por padrão, eles passam a pedir isso explicitamente.
/// </summary>
internal static class Exposicao
{
    public static QueryableConfigurationRegistry RegistryTudo() => new() { DefaultExposure = QueryableExposure.All };

    public static ReflectionPropertyPathProvider Tudo() => new(RegistryTudo());
}
