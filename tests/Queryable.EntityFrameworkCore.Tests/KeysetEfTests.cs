using global::Microsoft.EntityFrameworkCore;
using global::Microsoft.Extensions.DependencyInjection;
using Queryable.DynamicFilter.EntityFrameworkCore.Extensions;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Services;
using Queryable.DynamicFilter.Extensions;
using Xunit;

namespace Queryable.EntityFrameworkCore.Tests;

/// <summary>Paginação por cursor (keyset) traduzida para SQL contra SQLite.</summary>
public class KeysetEfTests(SqliteInMemoryFixture fixture) : IClassFixture<SqliteInMemoryFixture>
{
    private static PagedQueryService Servico(QueryableConfigurationRegistry? registry = null)
    {
        var provider = new ReflectionPropertyPathProvider(registry ?? new QueryableConfigurationRegistry());
        var sort = new SortBuilder(provider);
        return new PagedQueryService(new QuerySpecApplier(new FilterBuilder(provider), sort), sort);
    }

    private async Task<List<string>> PercorrerTudo(PagedQueryService servico, string? sort, int pageSize, Dictionary<string, string>? filtros = null)
    {
        var nomes = new List<string>();
        string? after = null;
        int paginas = 0;
        do
        {
            var spec = new QuerySpec<Produto> { Sort = sort, PageSize = pageSize, After = after, Filters = filtros ?? [] };
            KeysetPage<string> page = await servico.ApplyFilterKeysetAsync(fixture.Context.Produtos, spec, p => p.Nome);
            Assert.True(page.Items.Count <= pageSize);
            nomes.AddRange(page.Items);
            after = page.NextCursor;
            Assert.True(++paginas < 20, "loop de paginação");
        } while (after is not null);

        return nomes;
    }

    [Theory]
    [InlineData("nome", 2)]
    [InlineData("-nome", 4)]
    [InlineData("-preco,nome", 2)]
    [InlineData("categoria.nome,-preco,id", 1)]
    [InlineData("ativo,nome", 2)]
    public async Task PercorrerTodasAsPaginas_DevolveTudoNaOrdem_SemPularNemRepetir(string sort, int pageSize)
    {
        List<string> esperado = await new SortBuilder(new ReflectionPropertyPathProvider(new QueryableConfigurationRegistry()))
            .ApplySort(fixture.Context.Produtos, sort).Select(p => p.Nome).ToListAsync();

        Assert.Equal(esperado, await PercorrerTudo(Servico(), sort, pageSize));
    }

    [Fact]
    public async Task ComFiltro_PercorreSoOFiltrado()
    {
        List<string> nomes = await PercorrerTudo(Servico(), "nome", 1, new() { ["ativo"] = "true" });
        Assert.Equal(["Cabo HDMI", "Mouse Gamer", "Notebook", "Teclado Mecanico"], nomes);
    }

    [Fact]
    public async Task UltimaPagina_SemProximoCursor()
    {
        var spec = new QuerySpec<Produto> { Sort = "nome", PageSize = 10 };
        KeysetPage<string> page = await Servico().ApplyFilterKeysetAsync(fixture.Context.Produtos, spec, p => p.Nome);

        Assert.Equal(6, page.Items.Count);
        Assert.False(page.HasNext);
        Assert.Null(page.NextCursor);
    }

    private sealed class OrdemPadrao : QueryableConfiguration<Produto>
    {
        public OrdemPadrao()
        {
            DefaultSort(p => p.Preco, descending: true);
            DefaultSort(p => p.Id);
        }
    }

    [Fact]
    public async Task SemSort_UsaDefaultSort()
    {
        var registry = new QueryableConfigurationRegistry();
        registry.Register(new OrdemPadrao());

        List<string> nomes = await PercorrerTudo(Servico(registry), null, 4);

        Assert.Equal(["Notebook", "Monitor 24 Polegadas", "Impressora", "Teclado Mecanico", "Mouse Gamer", "Cabo HDMI"], nomes);
    }

    [Fact]
    public async Task SemSortNemDefaultSort_LancaInvalidOperation()
    {
        var spec = new QuerySpec<Produto> { PageSize = 2 };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Servico().ApplyFilterKeysetAsync(fixture.Context.Produtos, spec, p => p.Nome));
    }

    [Theory]
    [InlineData("nao-e-base64!!")]
    [InlineData("WzFd")]        // [1] — número de chaves errado para sort=-preco,nome
    [InlineData("WyJ4IiwieSJd")] // ["x","y"] — "x" não é decimal
    public async Task CursorInvalido_ArgumentExceptionComCodigo(string after)
    {
        var spec = new QuerySpec<Produto> { Sort = "-preco,nome", PageSize = 2, After = after };

        ArgumentException ex = await Assert.ThrowsAsync<QueryableException>(() =>
            Servico().ApplyFilterKeysetAsync(fixture.Context.Produtos, spec, p => p.Nome));

        Assert.Equal(QueryableErrorCodes.InvalidValue, ex.GetQueryableErrorCode());
        Assert.Equal("after", ex.GetQueryableField());
    }

    [Fact]
    public async Task ServicoSemSortBuilder_LancaInvalidOperation()
    {
        var provider = new ReflectionPropertyPathProvider(new QueryableConfigurationRegistry());
        var servico = new PagedQueryService(new QuerySpecApplier(new FilterBuilder(provider), new SortBuilder(provider)));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            servico.ApplyFilterKeysetAsync(fixture.Context.Produtos, new QuerySpec<Produto> { Sort = "nome" }, p => p.Nome));
    }

    [Fact]
    public async Task ResolvidoPeloDI_SuportaCursor()
    {
        using ServiceProvider sp = new ServiceCollection().AddQueryableDynamicFilterEfCore().BuildServiceProvider();
        using IServiceScope scope = sp.CreateScope();
        var servico = scope.ServiceProvider.GetRequiredService<IPagedQueryService>();

        KeysetPage<string> page = await servico.ApplyFilterKeysetAsync(
            fixture.Context.Produtos, new QuerySpec<Produto> { Sort = "nome", PageSize = 2 }, p => p.Nome);

        Assert.Equal(["Cabo HDMI", "Impressora"], page.Items);
        Assert.True(page.HasNext);
    }
}
