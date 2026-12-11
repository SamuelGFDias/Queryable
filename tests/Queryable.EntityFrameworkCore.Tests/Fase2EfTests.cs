using global::Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Extensions;
using Xunit;

namespace Queryable.EntityFrameworkCore.Tests;

/// <summary>Fase 2 traduzida para SQL: operadores novos e ordenação padrão.</summary>
public class Fase2EfTests(SqliteInMemoryFixture fixture) : IClassFixture<SqliteInMemoryFixture>
{
    private async Task<string[]> Nomes(params (string Key, string Value)[] filtros) =>
        (await fixture.Context.Produtos
            .Where(new FilterBuilder().BuildPredicate<Produto>(filtros.ToDictionary(f => f.Key, f => f.Value)))
            .OrderBy(p => p.Nome).Select(p => p.Nome).ToListAsync()).ToArray();

    [Fact] public async Task StartsWith() => Assert.Equal(["Monitor 24 Polegadas", "Mouse Gamer"], await Nomes(("nome__startswith", "Mo")));
    [Fact] public async Task EndsWith() => Assert.Equal(["Cabo HDMI"], await Nomes(("nome__endswith", "HDMI")));
    [Fact] public async Task IContains() => Assert.Equal(["Cabo HDMI"], await Nomes(("nome__icontains", "hdmi")));
    [Fact] public async Task Nin() => Assert.Equal(["Impressora"], await Nomes(("categoriaid__nin", "1,2")));
    [Fact] public async Task IsNull() => Assert.Equal(["Cabo HDMI", "Notebook"], await Nomes(("nomesocial__isnull", "false")));

    private sealed class OrdemPadrao : QueryableConfiguration<Produto>
    {
        public OrdemPadrao()
        {
            DefaultSort(p => p.Categoria.Nome);
            DefaultSort(p => p.Preco, descending: true);
        }
    }

    [Fact]
    public async Task DefaultSort_TraduzidaParaOrderByThenBy()
    {
        var registry = new QueryableConfigurationRegistry();
        registry.Register(new OrdemPadrao());
        var sort = new SortBuilder(new ReflectionPropertyPathProvider(registry));

        List<string> nomes = await sort.ApplySort(fixture.Context.Produtos, null).Select(p => p.Nome).ToListAsync();

        Assert.Equal(["Impressora", "Notebook", "Cabo HDMI", "Monitor 24 Polegadas", "Teclado Mecanico", "Mouse Gamer"], nomes);
    }
}
