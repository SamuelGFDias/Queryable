using Microsoft.AspNetCore.Diagnostics;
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
builder.Services.AddProblemDetails();

var app = builder.Build();

// Erro de entrada do cliente (campo inexistente, valor inválido, limite...) vira 400 com o código estável.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    Exception? error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    if (error is ArgumentException argument && argument.GetQueryableErrorCode() is { } code)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await Results.Problem(
            title: "Consulta inválida",
            detail: argument.Message,
            statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { ["errorCode"] = code, ["field"] = argument.GetQueryableField() })
            .ExecuteAsync(context);
        return;
    }

    // Minimal API: QuerySpec<T>.BindAsync devolve null em erro de sintaxe/limite e o framework responde 400
    // (em Development, lançando BadHttpRequestException). A mensagem original fica em HttpContext.Items.
    if (error is BadHttpRequestException bad)
    {
        context.Response.StatusCode = bad.StatusCode;
        await Results.Problem(
            title: "Consulta inválida",
            detail: context.Items[QuerySpec<Produto>.BindErrorKey] as string ?? bad.Message,
            statusCode: bad.StatusCode)
            .ExecuteAsync(context);
        return;
    }

    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await Results.Problem(statusCode: StatusCodes.Status500InternalServerError).ExecuteAsync(context);
}));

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
