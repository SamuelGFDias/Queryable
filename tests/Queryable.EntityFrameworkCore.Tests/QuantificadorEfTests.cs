using global::Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Filtering;
using Xunit;

namespace Queryable.EntityFrameworkCore.Tests;

/// <summary>any/all traduzidos para SQL de verdade (EXISTS / NOT EXISTS) contra SQLite.</summary>
public class QuantificadorEfTests(SqliteInMemoryFixture fixture) : IClassFixture<SqliteInMemoryFixture>
{
    private IQueryable<Categoria> Filtrar(string expressao) =>
        fixture.Context.Categorias.Where(new FilterBuilder(Exposicao.Tudo()).BuildPredicate<Categoria>(FilterExpressionParser.Parse(expressao)));

    private async Task<string[]> Nomes(string expressao) =>
        (await Filtrar(expressao).OrderBy(c => c.Id).Select(c => c.Nome).ToListAsync()).ToArray();

    [Fact]
    public async Task Any_ComCondicao() =>
        Assert.Equal(["Perifericos"], await Nomes("produtos any (preco__gte=800 and preco__lt=1000)"));

    [Fact]
    public async Task All_ComCondicao() =>
        Assert.Equal(["Informatica"], await Nomes("produtos all (ativo=true)"));

    [Fact]
    public async Task Any_SemCondicao_E_AllEmTodas() =>
        Assert.Equal(["Perifericos", "Informatica", "Escritorio"], await Nomes("produtos any"));

    [Fact]
    public async Task Not_Any() =>
        Assert.Equal(["Informatica"], await Nomes("not (produtos any (ativo=false))"));

    [Fact]
    public void TraducaoUsaExists()
    {
        string sql = Filtrar("produtos any (ativo=true) and produtos all (preco__gt=10)").ToQueryString();

        Assert.Contains("EXISTS", sql);
        Assert.Contains("NOT EXISTS", sql);
    }
}
