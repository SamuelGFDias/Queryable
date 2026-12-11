using Microsoft.Extensions.Primitives;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;
using Xunit;

namespace Queryable.Tests;

public class EntidadeComTiposExtras
{
    public int Id { get; set; }
    public DateTimeOffset AlteradoEm { get; set; }
    public TimeSpan Duracao { get; set; }
    public DateTimeOffset? RevisadoEm { get; set; }
    public char Letra { get; set; }

    // Indexer e propriedade com getter privado: não podem virar alias.
    public string this[int indice] => indice.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Segredo { private get; set; } = "x";
}

/// <summary>
/// Correções da fase 1 do plano de melhoria: erros de conversão viram <see cref="ArgumentException"/>,
/// tipos sem <see cref="IConvertible"/> passam a ser suportados, indexers saem do mapa, chave repetida
/// na query string tem regra definida, teto de campos em <c>sort</c> e overflow de paginação.
/// </summary>
public class Fase1CorrecoesTests
{
    private static readonly FilterBuilder Builder = new();

    private static List<Produto> Produtos() =>
    [
        new() { Id = Guid.NewGuid(), Nome = "A", Preco = 10m, NumeroOpcional = 1 },
        new() { Id = Guid.NewGuid(), Nome = "B", Preco = 20m },
    ];

    private static List<Produto> Filtrar(params (string Key, string Value)[] filtros) =>
        Produtos().AsQueryable()
                  .Where(Builder.BuildPredicate<Produto>(filtros.ToDictionary(f => f.Key, f => f.Value)))
                  .ToList();

    [Theory]
    [InlineData("valor", "abc")]          // decimal
    [InlineData("peso__gt", "1.2.3")]      // double
    [InlineData("id", "nao-e-guid")]       // Guid
    [InlineData("numeroopcional", "9999999999999")] // int? (overflow)
    [InlineData("criadoem__gte", "ontem")] // DateTime
    [InlineData("dataonly", "31/02/2024")] // DateOnly
    [InlineData("ativo", "talvez")]        // bool
    public void ValorMalFormatado_LancaArgumentException_NaoFormatException(string chave, string valor)
    {
        ArgumentException ex = Assert.Throws<QueryableException>(() => Filtrar((chave, valor)));

        Assert.Contains(valor, ex.Message);
        Assert.NotNull(ex.InnerException);
    }

    [Fact]
    public void ValorMalFormatadoDentroDeIn_LancaArgumentException()
    {
        Assert.Throws<QueryableException>(() => Filtrar(("valor__in", "10,abc")));
    }

    [Fact]
    public void Null_EmCampoNaoAnulavel_LancaArgumentException()
    {
        ArgumentException ex = Assert.Throws<QueryableException>(() => Filtrar(("valor", "null")));
        Assert.Contains("null", ex.Message);
    }

    [Fact]
    public void Null_EmCampoAnulavel_ContinuaFuncionando()
    {
        Produto unico = Assert.Single(Filtrar(("numeroopcional", "null")));
        Assert.Equal("B", unico.Nome);
    }

    [Fact]
    public void DateTimeOffset_TimeSpan_EChar_SaoFiltraveis()
    {
        var instante = new DateTimeOffset(2024, 5, 1, 12, 0, 0, TimeSpan.FromHours(-3));
        List<EntidadeComTiposExtras> dados =
        [
            new() { Id = 1, AlteradoEm = instante, Duracao = TimeSpan.FromMinutes(90), RevisadoEm = instante, Letra = 'a' },
            new() { Id = 2, AlteradoEm = instante.AddDays(1), Duracao = TimeSpan.FromMinutes(30), Letra = 'b' },
        ];

        int[] Ids(params (string, string)[] f) => dados.AsQueryable()
            .Where(Builder.BuildPredicate<EntidadeComTiposExtras>(f.ToDictionary(x => x.Item1, x => x.Item2)))
            .Select(e => e.Id).ToArray();

        Assert.Equal([2], Ids(("alteradoem__gt", "2024-05-01T12:00:00-03:00")));
        Assert.Equal([1], Ids(("duracao__gte", "01:00:00")));
        Assert.Equal([1], Ids(("revisadoem", "2024-05-01T15:00:00Z")));
        Assert.Equal([2], Ids(("revisadoem", "null")));
        Assert.Equal([2], Ids(("letra", "b")));
        Assert.Equal([1, 2], Ids(("duracao__in", "00:30:00,01:30:00")));
    }

    [Fact]
    public void Indexer_EGetterPrivado_NaoEntramNoMapa()
    {
        var paths = PathExtension.BuildPropertyPaths<EntidadeComTiposExtras>();

        Assert.DoesNotContain("item", paths.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("segredo", paths.Keys, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("id", paths.Keys, StringComparer.OrdinalIgnoreCase);
    }

    private static QuerySpec<Produto> BuildSpec(params (string Key, StringValues Value)[] pares) =>
        QuerySpecModelBinder<Produto>.BuildSpec(pares.Select(p => new KeyValuePair<string, StringValues>(p.Key, p.Value)));

    [Fact]
    public void ChaveRepetida_OperadorComum_ValeAUltimaOcorrencia()
    {
        QuerySpec<Produto> spec = BuildSpec(("nome", new StringValues(["a", "b"])));

        Assert.Equal("b", spec.Filters["nome"]);
    }

    [Fact]
    public void ChaveRepetida_OperadorIn_SomaAsOcorrencias()
    {
        QuerySpec<Produto> spec = BuildSpec(("valor__in", new StringValues(["10", "20"])));

        Assert.Equal("10,20", spec.Filters["valor__in"]);
    }

    [Fact]
    public void Sort_AcimaDeMaxSortFields_LancaFilterLimitExceeded_NoBinderENoRequestQuery()
    {
        var limits = new FilterLimits { MaxSortFields = 2 };

        FilterLimitExceededException ex1 = Assert.Throws<FilterLimitExceededException>(() =>
            QuerySpecModelBinder<Produto>.BuildSpec(
                [new KeyValuePair<string, StringValues>("sort", "nome,-valor,peso")], limits));
        Assert.Equal(FilterLimitKind.MaxSortFields, ex1.Limit);
        Assert.Equal(3, ex1.Found);

        FilterLimitExceededException ex2 = Assert.Throws<FilterLimitExceededException>(() =>
            new RequestQuery { Sort = "nome,-valor,peso" }.ToQuerySpec<Produto>(limits));
        Assert.Equal(FilterLimitKind.MaxSortFields, ex2.Limit);
    }

    [Fact]
    public void Sort_NoLimite_EDefault10_Passam()
    {
        QuerySpecModelBinder<Produto>.BuildSpec(
            [new KeyValuePair<string, StringValues>("sort", "nome,-valor")], new FilterLimits { MaxSortFields = 2 });

        Assert.Equal(10, FilterLimits.Default.MaxSortFields);
    }

    [Fact]
    public void SkipCount_ComOverflow_LancaArgumentException()
    {
        Assert.Throws<QueryableException>(() => QuerySpecApplier.SkipCount(int.MaxValue, 1000));
        Assert.Equal(20, QuerySpecApplier.SkipCount(3, 10));
    }

    [Fact]
    public void ApplyPaged_PaginaEnorme_LancaArgumentException_NaoSkipNegativo()
    {
        var applier = new QuerySpecApplier(Builder, new SortBuilder());
        var spec = new QuerySpec<Produto> { Page = int.MaxValue, PageSize = 100 };

        Assert.Throws<QueryableException>(() => applier.ApplyPaged(Produtos().AsQueryable(), spec).ToList());
    }

    [Fact]
    public void ToPagedResultWithoutCount_ComItemExtra_DescartaEMarcaHasNext()
    {
        PagedResult<int> comMais = new List<int> { 1, 2, 3 }.ToPagedResultWithoutCount(page: 1, pageSize: 2);
        Assert.Equal([1, 2], comMais.Items);
        Assert.True(comMais.Meta.HasNext);

        PagedResult<int> ultima = new List<int> { 1 }.ToPagedResultWithoutCount(page: 2, pageSize: 2);
        Assert.False(ultima.Meta.HasNext);
        Assert.True(ultima.Meta.HasPrevious);
    }
}
