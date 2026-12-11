using global::Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;
using Xunit;

namespace Queryable.EntityFrameworkCore.Tests;

/// <summary>Exposição segura por padrão (11.0) traduzida para SQL: For(...) libera navegação e coleção.</summary>
public class ExposicaoPadraoEfTests(SqliteInMemoryFixture fixture) : IClassFixture<SqliteInMemoryFixture>
{
    // Genérica: a varredura de assembly ignora definições genéricas.
    private sealed class Cfg<T> : QueryableConfiguration<T> where T : class
    {
        public Cfg<T> Mapear<TP>(System.Linq.Expressions.Expression<Func<T, TP>> s, string? alias = null)
        {
            var b = For(s);
            if (alias is not null) b.As(alias);
            return this;
        }
    }

    [Fact]
    public async Task NavegacaoMapeadaPorFor_TraduzJoin()
    {
        var registry = new QueryableConfigurationRegistry();
        registry.Register(new Cfg<Produto>().Mapear(p => p.Categoria.Nome, "categoria"));
        var builder = new FilterBuilder(new ReflectionPropertyPathProvider(registry));

        List<string> nomes = await fixture.Context.Produtos
            .Where(builder.BuildPredicate<Produto>(new Dictionary<string, string> { ["categoria"] = "Escritorio" }))
            .Select(p => p.Nome).ToListAsync();

        Assert.Equal(["Impressora"], nomes);
        Assert.Throws<QueryableException>(() =>
            builder.BuildPredicate<Produto>(new Dictionary<string, string> { ["categoria.nome"] = "Escritorio" }));
    }

    [Fact]
    public async Task ColecaoMapeadaPorFor_AnyTraduzExists()
    {
        var registry = new QueryableConfigurationRegistry();
        registry.Register(new Cfg<Categoria>().Mapear(c => c.Produtos));
        var builder = new FilterBuilder(new ReflectionPropertyPathProvider(registry));

        IQueryable<string> query = fixture.Context.Categorias
            .Where(builder.BuildPredicate<Categoria>(FilterExpressionParser.Parse("produtos any (ativo=false)")))
            .OrderBy(c => c.Nome)
            .Select(c => c.Nome);

        Assert.Contains("EXISTS", query.ToQueryString());
        Assert.Equal(["Escritorio", "Perifericos"], await query.ToListAsync());
    }
}
