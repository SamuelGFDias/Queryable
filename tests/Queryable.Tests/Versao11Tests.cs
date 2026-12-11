using System.Reflection;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;
using Queryable.DynamicFilter.Interfaces;
using Xunit;

namespace Queryable.Tests;

/// <summary>Mudanças de contrato da 11.0.</summary>
public class Versao11Tests
{
    [Fact]
    public void PageMeta_TotalCountAcimaDeInt_CalculaTotalPagesSemOverflow()
    {
        var meta = new PageMeta { Page = 1, PageSize = 10, TotalCount = 30_000_000_005L };

        Assert.Equal(3_000_000_001L, meta.TotalPages);
        Assert.True(meta.HasNext);
    }

    [Fact]
    public void ToPagedResultWithoutCount_NaoAlteraAListaRecebida()
    {
        int[] itens = [1, 2, 3];

        PagedResult<int> page = itens.ToPagedResultWithoutCount(1, 2);

        Assert.Equal([1, 2], page.Items);
        Assert.True(page.Meta.HasNext);
        Assert.Equal([1, 2, 3], itens);
    }

    [Fact]
    public void PagedResult_EhImutavel_ComWith()
    {
        PagedResult<int> page = new[] { 1 }.ToPagedResult(1, 10, 1);
        PagedResult<int> outra = page with { Meta = page.Meta with { Page = 2 } };

        Assert.Equal(1, page.Meta.Page);
        Assert.Equal(2, outra.Meta.Page);
    }
}

/// <summary>Exposição segura por padrão (11.0): só escalares da raiz sem configuração.</summary>
public class ExposicaoPadraoTests
{
    // Genérica de propósito: a varredura de assembly (AddQueryableConfigurationsFromAssembly) ignora
    // definições genéricas, então esta configuração não vaza para outros testes.
    private sealed class Cfg<T> : QueryableConfiguration<T> where T : class
    {
        public Cfg<T> Tudo() { ExposeAll(); return this; }
        public Cfg<T> Exp(QueryableExposure e) { Expose(e); return this; }
        public Cfg<T> Mapear<TP>(System.Linq.Expressions.Expression<Func<T, TP>> s, string? alias = null)
        {
            var b = For(s);
            if (alias is not null) b.As(alias);
            return this;
        }
    }

    private static List<Produto> Produtos()
    {
        var papelaria = new Categoria { Id = 1, Nome = "Papelaria" };
        var info = new Categoria { Id = 2, Nome = "Informatica" };
        return
        [
            new() { Nome = "Caderno", Preco = 10m, Ativo = true, Categoria = papelaria },
            new() { Nome = "Mouse", Preco = 50m, Ativo = false, Categoria = info },
        ];
    }

    private static string[] Nomes(IPropertyPathProvider provider, string chave, string valor) =>
        Produtos().AsQueryable()
            .Where(new FilterBuilder(provider).BuildPredicate<Produto>(new Dictionary<string, string> { [chave] = valor }))
            .Select(p => p.Nome).ToArray();

    private static IPropertyPathProvider Provider(Action<QueryableConfigurationRegistry>? configurar = null)
    {
        var registry = new QueryableConfigurationRegistry();
        configurar?.Invoke(registry);
        return new ReflectionPropertyPathProvider(registry);
    }

    [Fact]
    public void SemConfiguracao_EscalaresDaRaizContinuamFiltraveis()
    {
        Assert.Equal(["Caderno"], Nomes(Provider(), "ativo", "true"));
        Assert.Equal(["Mouse"], Nomes(Provider(), "valor__gt", "20"));
    }

    [Fact]
    public void SemConfiguracao_NavegacaoNaoEhEnderecavel()
    {
        QueryableException ex = Assert.Throws<QueryableException>(() => Nomes(Provider(), "categoria.nome", "Papelaria"));
        Assert.Equal(QueryableErrorCodes.FieldNotFilterable, ex.ErrorCode);

        Assert.Throws<QueryableException>(() =>
            new SortBuilder(Provider()).ApplySort(Produtos().AsQueryable(), "categoria.nome"));
    }

    [Fact]
    public void SemConfiguracao_MapaSoTemEscalaresDeUmNivel()
    {
        IReadOnlyDictionary<string, IReadOnlyList<PropertyInfo>> mapa = Provider().GetPaths<Produto>();

        Assert.All(mapa.Values, caminho => Assert.Single(caminho));
        Assert.DoesNotContain("categoria", mapa.Keys);
        Assert.DoesNotContain("produtos", Provider().GetPaths<Categoria>().Keys);
    }

    [Fact]
    public void ExposeAll_NoTipo_RestauraNavegacao()
    {
        Assert.Equal(["Caderno"], Nomes(Provider(r => r.Register(new Cfg<Produto>().Tudo())), "categoria.nome", "Papelaria"));
    }

    [Fact]
    public void DefaultExposureAll_NoRegistry_RestauraNavegacao()
    {
        Assert.Equal(["Caderno"], Nomes(Provider(r => r.DefaultExposure = QueryableExposure.All), "categoria.nome", "Papelaria"));
    }

    [Fact]
    public void ExposeNoTipo_SobrepoeODefaultDoRegistry()
    {
        IPropertyPathProvider provider = Provider(r =>
        {
            r.DefaultExposure = QueryableExposure.All;
            r.Register(new Cfg<Produto>().Exp(QueryableExposure.RootScalars));
        });

        Assert.Throws<QueryableException>(() => Nomes(provider, "categoria.nome", "Papelaria"));
    }

    [Fact]
    public void For_ExpoeNavegacaoMesmoNoPadraoSeguro()
    {
        IPropertyPathProvider provider = Provider(r => r.Register(new Cfg<Produto>().Mapear(p => p.Categoria.Nome, "categoria")));

        Assert.Equal(["Mouse"], Nomes(provider, "categoria", "Informatica"));
        Assert.Throws<QueryableException>(() => Nomes(provider, "categoria.nome", "Informatica"));
    }

    [Fact]
    public void Quantificador_ExigeColecaoExpostaPorFor()
    {
        var categorias = new List<Categoria>
        {
            new() { Id = 1, Produtos = [new() { Ativo = true }] },
            new() { Id = 2, Produtos = [new() { Ativo = false }] },
        };
        FilterNode filtro = FilterExpressionParser.Parse("produtos any (ativo=true)");

        Assert.Throws<QueryableException>(() => new FilterBuilder(Provider()).BuildPredicate<Categoria>(filtro));

        var builder = new FilterBuilder(Provider(r => r.Register(new Cfg<Categoria>().Mapear(c => c.Produtos))));
        Assert.Equal([1], categorias.AsQueryable().Where(builder.BuildPredicate<Categoria>(filtro)).Select(c => c.Id).ToArray());
    }

    [Fact]
    public void AddQueryableDefaultExposure_ConfiguraORegistryCompartilhado()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection()
            .AddQueryableDynamicFilter()
            .AddQueryableDefaultExposure(QueryableExposure.All);

        using var sp = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var registry = (QueryableConfigurationRegistry)sp.GetService(typeof(QueryableConfigurationRegistry))!;

        Assert.Equal(QueryableExposure.All, registry.DefaultExposure);
    }
}

/// <summary>Integração com ASP.NET Core na 11.0: Options pattern e conversor JSON configurado automaticamente.</summary>
public class AspNetCoreIntegracaoTests
{
    private static string GrupoComCondicoes(int n) =>
        "{\"logic\":\"and\",\"children\":[" + string.Join(",", Enumerable.Range(0, n).Select(i => $"{{\"field\":\"nome\",\"value\":\"{i}\"}}")) + "]}";

    [Fact]
    public void LimitesConfigurados_ChegamAoJsonDoMinimalApiEDoMvc_SemRegistroManual()
    {
        using var sp = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(
            new Microsoft.Extensions.DependencyInjection.ServiceCollection().AddQueryableDynamicFilter(l => l.MaxNodes = 300));

        var minimal = (Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>)
            sp.GetService(typeof(Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions>))!;
        var mvc = (Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>)
            sp.GetService(typeof(Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Mvc.JsonOptions>))!;

        string json = GrupoComCondicoes(150);
        Assert.NotNull(System.Text.Json.JsonSerializer.Deserialize<FilterNode>(json, minimal.Value.SerializerOptions));
        Assert.NotNull(System.Text.Json.JsonSerializer.Deserialize<FilterNode>(json, mvc.Value.JsonSerializerOptions));

        // Sem configuração, o atributo do tipo valida pelos defaults (100 nós).
        Assert.Throws<FilterLimitExceededException>(() => System.Text.Json.JsonSerializer.Deserialize<FilterNode>(json));
    }

    [Fact]
    public void FilterLimits_OrdemDeRegistroNaoImportaMais()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection()
            .AddQueryableDynamicFilter()
            .AddQueryableDynamicFilter(l => l.MaxPageSize = 50)
            .AddQueryableDynamicFilter(l => l.MaxDepth = 3);

        using var sp = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var limits = (FilterLimits)sp.GetService(typeof(FilterLimits))!;

        Assert.Equal(50, limits.MaxPageSize);
        Assert.Equal(3, limits.MaxDepth);
    }

    [Fact]
    public async Task BindAsync_ErroDeSintaxe_LancaBadHttpRequestComQueryableExceptionDentro()
    {
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.QueryString = new Microsoft.AspNetCore.Http.QueryString("?filter=nome%3D(");

        var ex = await Assert.ThrowsAsync<Microsoft.AspNetCore.Http.BadHttpRequestException>(
            () => QuerySpec<Produto>.BindAsync(context, null!).AsTask());

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(QueryableErrorCodes.FilterSyntax, Assert.IsType<FilterExpressionSyntaxException>(ex.InnerException).ErrorCode);
    }
}
