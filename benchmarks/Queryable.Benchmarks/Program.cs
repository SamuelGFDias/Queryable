using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Builders;
using Queryable.DynamicFilter.Filtering;

// dotnet run -c Release --project benchmarks/Queryable.Benchmarks -- --filter '*'
BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);

public class Produto
{
    public int Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public decimal Preco { get; set; }
    public bool Ativo { get; set; }
    public DateTime CriadoEm { get; set; }
    public int CategoriaId { get; set; }
    public Categoria Categoria { get; set; } = null!;
}

public class Categoria
{
    public int Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public List<Produto> Produtos { get; set; } = [];
}

public class BenchDb(DbContextOptions<BenchDb> options) : DbContext(options)
{
    public DbSet<Produto> Produtos => Set<Produto>();
    public DbSet<Categoria> Categorias => Set<Categoria>();
}

/// <summary>
/// Custo de montar a Expression (sem banco) e de montar + traduzir para SQL com o EF Core.
/// O segundo mede o efeito da parametrização: com valores como parâmetro, consultas com valores
/// diferentes reaproveitam o cache de consultas compiladas do EF.
/// </summary>
[MemoryDiagnoser]
public class FiltroBenchmarks
{
    private readonly FilterBuilder _filter = new();
    private readonly SortBuilder _sort = new();
    private SqliteConnection _connection = null!;
    private BenchDb _db = null!;
    private int _i;

    private static readonly Dictionary<string, string> Simples = new() { ["nome__contains"] = "a", ["preco__gte"] = "10", ["ativo"] = "true" };
    private static readonly FilterNode Composto = FilterExpressionParser.Parse(
        "(nome__icontains=\"mouse\" or categoria.nome=Perifericos) and preco__gte=10 and not (id__in=(1,2,3))");

    [GlobalSetup]
    public void Setup()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
        _db = new BenchDb(new DbContextOptionsBuilder<BenchDb>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    [Benchmark]
    public object BuildPredicate_Dicionario() => _filter.BuildPredicate<Produto>(Simples);

    [Benchmark]
    public object BuildPredicate_ArvoreComposta() => _filter.BuildPredicate<Produto>(Composto);

    [Benchmark]
    public object Parse_MiniLinguagem() =>
        FilterExpressionParser.Parse("(nome__icontains=\"mouse\" or categoria.nome=Perifericos) and preco__gte=10");

    [Benchmark]
    public object ApplySort_TresCampos() => _sort.ApplySort(_db.Produtos, "categoria.nome,-preco,id").Expression;

    [Benchmark(Description = "EF: montar + traduzir, valor diferente a cada chamada")]
    public string Ef_ToQueryString_ValoresVariados()
    {
        var filtros = new Dictionary<string, string> { ["preco__gte"] = (_i++ % 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) };
        return _db.Produtos.Where(_filter.BuildPredicate<Produto>(filtros)).ToQueryString();
    }
}
