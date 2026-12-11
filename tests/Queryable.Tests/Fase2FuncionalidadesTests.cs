using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;
using Xunit;

namespace Queryable.Tests;

/// <summary>Fase 2: operadores novos, ordenação padrão por configuração e código de erro estável.</summary>
public class Fase2FuncionalidadesTests
{
    private static List<Produto> Produtos() =>
    [
        new() { Nome = "Caneta Azul", NomeSocial = null, Preco = 10m, NumeroOpcional = 1, CriadoEm = new DateTime(2024, 1, 1) },
        new() { Nome = "caderno", NomeSocial = "Cad", Preco = 20m, CriadoEm = new DateTime(2024, 3, 1) },
        new() { Nome = "Lápis Azul", NomeSocial = "Lap", Preco = 30m, CriadoEm = new DateTime(2024, 2, 1) },
    ];

    private static string[] Nomes(params (string Key, string Value)[] filtros) =>
        Produtos().AsQueryable()
                  .Where(new FilterBuilder().BuildPredicate<Produto>(filtros.ToDictionary(f => f.Key, f => f.Value)))
                  .Select(p => p.Nome).ToArray();

    [Fact] public void StartsWith() => Assert.Equal(["Caneta Azul"], Nomes(("nome__startswith", "Can")));
    [Fact] public void EndsWith() => Assert.Equal(["Caneta Azul", "Lápis Azul"], Nomes(("nome__endswith", "Azul")));
    [Fact] public void IContains() => Assert.Equal(["Caneta Azul", "Lápis Azul"], Nomes(("nome__icontains", "AZUL")));
    [Fact] public void IStartsWith() => Assert.Equal(["Caneta Azul", "caderno"], Nomes(("nome__istartswith", "CA")));
    [Fact] public void IEndsWith() => Assert.Equal(["caderno"], Nomes(("nome__iendswith", "RNO")));
    [Fact] public void Nin() => Assert.Equal(["Caneta Azul"], Nomes(("valor__nin", "20,30")));
    [Fact] public void IsNull_True() => Assert.Equal(["Caneta Azul"], Nomes(("nomesocial__isnull", "true")));
    [Fact] public void IsNull_False_EmNullableDeValor() => Assert.Equal(["Caneta Azul"], Nomes(("numeroopcional__isnull", "false")));

    [Fact]
    public void IsNull_ValorInvalido_ArgumentException()
    {
        ArgumentException ex = Assert.Throws<QueryableException>(() => Nomes(("nomesocial__isnull", "talvez")));
        Assert.Equal(QueryableErrorCodes.InvalidValue, ex.GetQueryableErrorCode());
    }

    [Fact]
    public void OperadorDeTextoEmCampoNaoTexto_OperatorNotSupported()
    {
        Assert.Equal(QueryableErrorCodes.OperatorNotSupported,
            Assert.Throws<QueryableException>(() => Nomes(("valor__startswith", "1"))).ErrorCode);
        Assert.Equal(QueryableErrorCodes.OperatorNotSupported,
            Assert.Throws<QueryableException>(() => Nomes(("valor__isnull", "true"))).ErrorCode);
    }

    [Fact]
    public void Nin_ContaParaMaxInItems_ENaMiniLinguagemExigeParenteses()
    {
        FilterLimitExceededException ex = Assert.Throws<FilterLimitExceededException>(() =>
            FilterExpressionParser.Parse("valor__nin=(1,2,3)", new FilterLimits { MaxInItems = 2 }));
        Assert.Equal(FilterLimitKind.MaxInItems, ex.Limit);

        Assert.Throws<FilterExpressionSyntaxException>(() => FilterExpressionParser.Parse("valor__nin=1"));
    }

    [Fact]
    public void ErrorCode_ECampo_NasExcecoesDeEntrada()
    {
        ArgumentException campo = Assert.Throws<QueryableException>(() => Nomes(("inexistente", "1")));
        Assert.Equal(QueryableErrorCodes.FieldNotFilterable, campo.GetQueryableErrorCode());
        Assert.Equal("inexistente", campo.GetQueryableField());

        ArgumentException valor = Assert.Throws<QueryableException>(() => Nomes(("valor", "abc")));
        Assert.Equal(QueryableErrorCodes.InvalidValue, valor.GetQueryableErrorCode());

        ArgumentException sort = Assert.Throws<QueryableException>(() =>
            new SortBuilder().ApplySort(Produtos().AsQueryable(), "inexistente"));
        Assert.Equal(QueryableErrorCodes.FieldNotSortable, sort.GetQueryableErrorCode());

        FilterExpressionSyntaxException sintaxe = Assert.Throws<FilterExpressionSyntaxException>(() => FilterExpressionParser.Parse("nome=("));
        Assert.IsAssignableFrom<QueryableException>(sintaxe);
        Assert.Equal(QueryableErrorCodes.FilterSyntax, sintaxe.GetQueryableErrorCode());

        Assert.Null(new InvalidOperationException().GetQueryableErrorCode());
    }

    private sealed class ProdutoOrdemPadrao : QueryableConfiguration<Produto>
    {
        public ProdutoOrdemPadrao()
        {
            DefaultSort(p => p.CriadoEm, descending: true);
            DefaultSort(p => p.Nome);
        }
    }

    [Fact]
    public void DefaultSort_AplicadaSemSort_EIgnoradaComSort()
    {
        var registry = new QueryableConfigurationRegistry();
        registry.Register(new ProdutoOrdemPadrao());
        var sort = new SortBuilder(new ReflectionPropertyPathProvider(registry));

        Assert.Equal(["caderno", "Lápis Azul", "Caneta Azul"],
                     sort.ApplySort(Produtos().AsQueryable(), null).Select(p => p.Nome));
        Assert.Equal(["Caneta Azul", "caderno", "Lápis Azul"],
                     sort.ApplySort(Produtos().AsQueryable(), "valor").Select(p => p.Nome));
    }

    [Fact]
    public void SemDefaultSort_FallbackPreservaOrdemOriginal()
    {
        Assert.Equal(Produtos().Select(p => p.Nome), new SortBuilder().ApplySort(Produtos().AsQueryable(), "").Select(p => p.Nome));
    }
}

public class KeysetBinderTests
{
    [Fact]
    public void After_EhChaveReservada_NaoViraFiltro()
    {
        var spec = Queryable.DynamicFilter.Extensions.QuerySpecModelBinder<object>.BuildSpec(
            [new("after", "abc"), new("nome", "x")]);

        Assert.Equal("abc", spec.After);
        Assert.False(spec.Filters.ContainsKey("after"));
    }

    [Fact]
    public void RequestQuery_After_PassaParaOSpec()
    {
        var spec = new Queryable.DynamicFilter.Core.RequestQuery { After = "abc" }.ToQuerySpec<object>();
        Assert.Equal("abc", spec.After);
    }
}
