using System.Linq.Expressions;
using global::Microsoft.EntityFrameworkCore;
using global::Microsoft.Extensions.DependencyInjection;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Extensions;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;
using Queryable.DynamicFilter.EntityFrameworkCore.Services;
using Queryable.DynamicFilter.Filtering;
using Xunit;

namespace Queryable.EntityFrameworkCore.Tests;

/// <summary>
/// Fase 1 do plano de melhoria, provada contra SQLite (provider relacional de verdade):
/// valores de filtro viram parâmetros no SQL (não literais), <c>HasNext</c> correto com
/// <c>SkipTotalCount</c>, sobrecarga com <see cref="QuerySpec{T}"/> e registro de limites no
/// <c>AddQueryableDynamicFilterEfCore</c>.
/// </summary>
public class Fase1EfTests(SqliteInMemoryFixture fixture) : IClassFixture<SqliteInMemoryFixture>
{
    private readonly IPagedQueryService _service =
        new PagedQueryService(new QuerySpecApplier(new FilterBuilder(), new SortBuilder()));

    private IQueryable<Produto> Produtos => fixture.Context.Produtos;

    private static Expression<Func<Produto, ProdutoDto>> Projecao() =>
        p => new ProdutoDto { Id = p.Id, Nome = p.Nome, Preco = p.Preco, CategoriaNome = p.Categoria.Nome };

    private string Sql(params (string Key, string Value)[] filtros)
    {
        var predicate = new FilterBuilder().BuildPredicate<Produto>(filtros.ToDictionary(f => f.Key, f => f.Value));
        return Produtos.Where(predicate).ToQueryString();
    }

    [Theory]
    [InlineData("nome", "Mouse Gamer")]
    [InlineData("nome__contains", "Gamer")]
    [InlineData("preco__gte", "123.45")]
    [InlineData("categoriaid", "987")]
    public void ValorDeFiltro_ViraParametro_NaoLiteralNoSql(string chave, string valor)
    {
        string sql = Sql((chave, valor));
        string consulta = string.Join('\n', sql.Split('\n').Where(l => !l.StartsWith(".param", StringComparison.Ordinal)));

        Assert.Contains(".param set @", sql);
        Assert.Contains("@", consulta);
        Assert.DoesNotContain(valor, consulta);
    }

    [Fact]
    public void ValoresDiferentes_GeramOMesmoSql_ExcetoOsParametros()
    {
        static string SemDeclaracoes(string sql) =>
            string.Join('\n', sql.Split('\n').Where(l => !l.StartsWith(".param", StringComparison.Ordinal)));

        Assert.Equal(SemDeclaracoes(Sql(("categoriaid", "1"))), SemDeclaracoes(Sql(("categoriaid", "2"))));
    }

    [Fact]
    public void ListaDoIn_ViraParametro_NaoLiteraisNoSql()
    {
        string sql = Sql(("categoriaid__in", "11,22,33"));

        Assert.Contains("@", sql);
        Assert.DoesNotContain("11, 22, 33", sql);
    }

    [Fact]
    public async Task Parametrizacao_ContinuaRetornandoOsMesmosResultados()
    {
        var spec = new QuerySpec<Produto>();
        spec.Filters["categoriaid__in"] = "1,2";
        spec.Filters["nome__contains"] = "o";
        spec.Sort = "preco";

        PagedResult<ProdutoDto> result = await _service.ApplyFilterPaginatedAsync(Produtos, spec, Projecao());

        Assert.Equal(["Cabo HDMI", "Mouse Gamer", "Teclado Mecanico", "Monitor 24 Polegadas", "Notebook"],
                     result.Items.Select(i => i.Nome));
    }

    [Fact]
    public async Task SkipTotalCount_HasNextReflete_SeExisteProximaPagina()
    {
        var primeira = new RequestQuery { QueryFilter = "ativo=true", PageSize = 3, SkipTotalCount = true, Sort = "nome" };
        PagedResult<ProdutoDto> p1 = await _service.ApplyFilterPaginatedAsync(Produtos, primeira, Projecao());

        Assert.Equal(3, p1.Items.Count);
        Assert.True(p1.Meta.HasNext);
        Assert.Equal(0, p1.Meta.TotalCount);

        var segunda = new RequestQuery { QueryFilter = "ativo=true", PageSize = 3, SkipTotalCount = true, Sort = "nome", Page = 2 };
        PagedResult<ProdutoDto> p2 = await _service.ApplyFilterPaginatedAsync(Produtos, segunda, Projecao());

        Assert.Single(p2.Items);
        Assert.False(p2.Meta.HasNext);
        Assert.True(p2.Meta.HasPrevious);
    }

    [Fact]
    public async Task SobrecargaComQuerySpec_EComIProjectable_Funcionam()
    {
        var spec = new QuerySpec<Produto> { Sort = "-preco", PageSize = 2 };
        spec.Filters["ativo"] = "true";

        PagedResult<ProdutoProjectableDto> result =
            await _service.ApplyFilterPaginatedAsync<Produto, ProdutoProjectableDto>(Produtos, spec);

        Assert.Equal(4, result.Meta.TotalCount);
        Assert.Equal(["Notebook", "Teclado Mecanico"], result.Items.Select(i => i.Nome));
    }

    [Fact]
    public void AddQueryableDynamicFilterEfCore_ComLimites_RegistraOsLimitesConfigurados()
    {
        var services = new ServiceCollection();
        services.AddQueryableDynamicFilterEfCore(l => l.MaxPageSize = 50);

        using ServiceProvider provider = services.BuildServiceProvider();

        Assert.Equal(50, provider.GetRequiredService<FilterLimits>().MaxPageSize);
        Assert.NotNull(provider.CreateScope().ServiceProvider.GetRequiredService<IPagedQueryService>());
    }
}
