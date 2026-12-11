using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Extensions;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;
using Queryable.DynamicFilter.Extensions;
using Queryable.Sample.Api;

var builder = WebApplication.CreateBuilder(args);

// Banco SQLite em memória: a conexão precisa ficar aberta enquanto a aplicação vive.
var connection = new SqliteConnection("Filename=:memory:");
connection.Open();
builder.Services.AddDbContext<LojaDbContext>(o => o.UseSqlite(connection));

// Queryable: configuração fluente + limites + serviço EF Core.
builder.Services
    .AddQueryableConfiguration<ProdutoQueryConfig>()
    .AddQueryableDynamicFilterEfCore(limits => limits.MaxPageSize = 100);

builder.Services.AddControllers(o => o.ModelBinderProviders.Insert(0, new QuerySpecModelBinderProvider()));
builder.Services.AddQueryableProblemDetails();

var app = builder.Build();

// Erro de entrada do cliente (campo inexistente, valor inválido, limite, sintaxe...) vira 400 com
// ProblemDetails e o código estável (errorCode/field) — AddQueryableProblemDetails() + UseExceptionHandler().
app.UseExceptionHandler();

using (IServiceScope scope = app.Services.CreateScope())
    LojaDbContext.Seed(scope.ServiceProvider.GetRequiredService<LojaDbContext>());

app.MapControllers();

// Caminho A com Minimal API: QuerySpec<T> tem BindAsync, então é montado da query string sozinho.
app.MapGet("/min/produtos", (QuerySpec<Produto> spec, LojaDbContext db, IPagedQueryService paged, CancellationToken ct) =>
    paged.ApplyFilterPaginatedAsync<Produto, ProdutoDto>(db.Produtos, spec, ct: ct));

// Paginação por cursor: ?after=<nextCursor da página anterior>. Sem sort, usa o DefaultSort (criadoEm desc, id).
app.MapGet("/min/produtos/cursor", (QuerySpec<Produto> spec, LojaDbContext db, IPagedQueryService paged, CancellationToken ct) =>
    paged.ApplyFilterKeysetAsync<Produto, ProdutoDto>(db.Produtos, spec, ct: ct));

app.Run();

/// <summary>Exposto para <c>WebApplicationFactory&lt;Program&gt;</c> nos testes de integração.</summary>
public partial class Program;
