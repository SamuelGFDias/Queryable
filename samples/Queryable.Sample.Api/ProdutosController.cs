using Microsoft.AspNetCore.Mvc;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;

namespace Queryable.Sample.Api;

/// <summary>Caminho A com controller: <c>[FromQuery] QuerySpec&lt;T&gt;</c> + <see cref="IPagedQueryService"/>.</summary>
[ApiController]
[Route("api/produtos")]
public class ProdutosController(LojaDbContext db, IPagedQueryService paged) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<ProdutoDto>> Get([FromQuery] QuerySpec<Produto> spec, CancellationToken ct) =>
        paged.ApplyFilterPaginatedAsync<Produto, ProdutoDto>(db.Produtos, spec, ct: ct);
}
