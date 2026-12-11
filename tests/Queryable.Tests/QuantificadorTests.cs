using System.Text.Json;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;
using Xunit;

namespace Queryable.Tests;

/// <summary>Quantificadores any/all sobre coleções (issue #4): modelo, parser, JSON, limites e compilador.</summary>
public class QuantificadorTests
{
    private static List<Categoria> Categorias() =>
    [
        new() { Id = 1, Nome = "Com ativos", Produtos = [new() { Nome = "A", Ativo = true, Preco = 5m }, new() { Nome = "B", Ativo = false, Preco = 50m }] },
        new() { Id = 2, Nome = "Todos ativos", Produtos = [new() { Nome = "C", Ativo = true, Preco = 20m }] },
        new() { Id = 3, Nome = "Vazia", Produtos = [] },
        new() { Id = 4, Nome = "Nenhum ativo", Produtos = [new() { Nome = "D", Ativo = false, Preco = 1m }] },
    ];

    private static int[] Ids(FilterNode filtro, FilterBuilder? builder = null) =>
        Categorias().AsQueryable()
                    .Where((builder ?? new FilterBuilder(Exposicao.Tudo())).BuildPredicate<Categoria>(filtro))
                    .Select(c => c.Id).ToArray();

    private static int[] Ids(string expressao) => Ids(FilterExpressionParser.Parse(expressao));

    [Fact]
    public void Any_ComCondicao() => Assert.Equal([1, 2], Ids("produtos any (ativo=true)"));

    [Fact]
    public void Any_SemCondicao_ColecaoNaoVazia() => Assert.Equal([1, 2, 4], Ids("produtos any"));

    [Fact]
    public void All_ColecaoVaziaEhVerdadeira() => Assert.Equal([2, 3], Ids("produtos all (ativo=true)"));

    [Fact]
    public void AnyEAll_Combinados_ExcluemAVazia() => Assert.Equal([2], Ids("produtos any and produtos all (ativo=true)"));

    [Fact]
    public void Not_Any_Nenhum() => Assert.Equal([3, 4], Ids("not (produtos any (ativo=true))"));

    [Fact]
    public void CondicaoInterna_CompostaComOperadores() =>
        Assert.Equal([1], Ids("produtos any (ativo=false and valor__gte=10)"));

    [Fact]
    public void AnyEAll_NaoSaoPalavrasReservadas_ComoValorOuCampo()
    {
        FilterNode node = FilterExpressionParser.Parse("nome=any or nome=all");
        var group = Assert.IsType<FilterGroup>(node);
        Assert.Equal(new FilterCondition("nome", "eq", "any"), group.Children[0]);
    }

    [Fact]
    public void Parser_AllSemCondicao_ErroDeSintaxe()
    {
        Assert.Throws<FilterExpressionSyntaxException>(() => FilterExpressionParser.Parse("produtos all"));
    }

    [Fact]
    public void Parser_ProduzOModeloEsperado()
    {
        Assert.Equal(
            new FilterQuantifier("produtos", FilterQuantifierKind.Any, new FilterCondition("ativo", "eq", "true")),
            FilterExpressionParser.Parse("produtos ANY (ativo=true)"));
    }

    [Theory]
    [InlineData("""{ "collection": "produtos", "any": { "field": "ativo", "value": "true" } }""")]
    [InlineData("""{ "collection": "produtos", "all": { "field": "ativo", "value": "true" } }""")]
    [InlineData("""{ "collection": "produtos", "any": null }""")]
    public void Json_RoundTrip(string json)
    {
        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;
        Assert.IsType<FilterQuantifier>(node);

        string again = JsonSerializer.Serialize(node);
        Assert.Equal(node, JsonSerializer.Deserialize<FilterNode>(again));
    }

    [Theory]
    [InlineData("""{ "collection": "produtos" }""")]
    [InlineData("""{ "collection": "produtos", "any": null, "all": null }""")]
    [InlineData("""{ "collection": "produtos", "all": null }""")]
    public void Json_Invalido(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FilterNode>(json));
    }

    [Fact]
    public void Limite_MaxQuantifierDepth()
    {
        var aninhado = new FilterQuantifier("a", FilterQuantifierKind.Any,
            new FilterQuantifier("b", FilterQuantifierKind.Any,
                new FilterQuantifier("c", FilterQuantifierKind.Any, null)));

        FilterLimitExceededException ex = Assert.Throws<FilterLimitExceededException>(() => FilterLimitValidator.Validate(aninhado));
        Assert.Equal(FilterLimitKind.MaxQuantifierDepth, ex.Limit);
        Assert.Equal(3, ex.Found);

        FilterLimitValidator.Validate(aninhado, new FilterLimits { MaxQuantifierDepth = 3 });
    }

    [Fact]
    public void Compilador_CampoQueNaoEhColecao_ArgumentException()
    {
        Assert.Throws<QueryableException>(() => Ids(new FilterQuantifier("nome", FilterQuantifierKind.Any, null)));
    }

    [Fact]
    public void Compilador_CampoInternoResolvidoNoTipoDoItem_ComConfiguracaoDoItem()
    {
        var registry = Exposicao.RegistryTudo();
        registry.Register(new ProdutoSomenteNome());
        var builder = new FilterBuilder(new ReflectionPropertyPathProvider(registry));

        // "ativo" foi escondido de Produto pela configuração: dentro do any também.
        Assert.Throws<QueryableException>(() =>
            Ids(FilterExpressionParser.Parse("produtos any (ativo=true)"), builder));
        Assert.Equal([2], Ids(FilterExpressionParser.Parse("produtos any (nome=C)"), builder));
    }

    private sealed class ProdutoSomenteNome : QueryableConfiguration<Produto>
    {
        public ProdutoSomenteNome()
        {
            For(p => p.Nome);
            OnlyMapped();
        }
    }
}
