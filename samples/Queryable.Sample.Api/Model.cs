using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Configuration;
using Queryable.DynamicFilter.Core;

namespace Queryable.Sample.Api;

public class Categoria
{
    public int Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public List<Produto> Produtos { get; set; } = [];
}

public class Produto
{
    public int Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public decimal Preco { get; set; }
    public bool Ativo { get; set; }
    public DateTime CriadoEm { get; set; }
    public string SenhaInterna { get; set; } = "segredo";
    public int CategoriaId { get; set; }
    public Categoria Categoria { get; set; } = null!;
}

public sealed record ProdutoDto(int Id, string Nome, decimal Preco, string Categoria)
    : IProjectable<Produto, ProdutoDto>
{
    public static Expression<Func<Produto, ProdutoDto>> Projection =>
        p => new ProdutoDto(p.Id, p.Nome, p.Preco, p.Categoria.Nome);
}

/// <summary>Superfície exposta de <see cref="Produto"/>: sem <c>SenhaInterna</c>, com ordem padrão estável.</summary>
public sealed class ProdutoQueryConfig : QueryableConfiguration<Produto>
{
    public ProdutoQueryConfig()
    {
        Ignore(p => p.SenhaInterna);
        For(p => p.Categoria.Nome).As("categoria");
        DefaultSort(p => p.CriadoEm, descending: true);
        DefaultSort(p => p.Id);
    }
}

public class LojaDbContext(DbContextOptions<LojaDbContext> options) : DbContext(options)
{
    public DbSet<Produto> Produtos => Set<Produto>();
    public DbSet<Categoria> Categorias => Set<Categoria>();

    public static void Seed(LojaDbContext db)
    {
        db.Database.EnsureCreated();
        if (db.Produtos.Any())
            return;

        var perifericos = new Categoria { Id = 1, Nome = "Perifericos" };
        var informatica = new Categoria { Id = 2, Nome = "Informatica" };
        db.AddRange(
            new Produto { Id = 1, Nome = "Mouse", Preco = 150m, Ativo = true, CriadoEm = new DateTime(2024, 1, 1), Categoria = perifericos },
            new Produto { Id = 2, Nome = "Teclado", Preco = 300m, Ativo = true, CriadoEm = new DateTime(2024, 2, 1), Categoria = perifericos },
            new Produto { Id = 3, Nome = "Monitor", Preco = 900m, Ativo = false, CriadoEm = new DateTime(2024, 3, 1), Categoria = perifericos },
            new Produto { Id = 4, Nome = "Notebook", Preco = 3500m, Ativo = true, CriadoEm = new DateTime(2024, 4, 1), Categoria = informatica });
        db.SaveChanges();
    }
}
