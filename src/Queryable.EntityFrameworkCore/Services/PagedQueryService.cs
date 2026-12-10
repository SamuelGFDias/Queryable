using System.Linq.Expressions;
using global::Microsoft.EntityFrameworkCore;
using Queryable.Core;
using Queryable.EntityFrameworkCore.Interfaces;
using Queryable.Extensions;
using Queryable.Filtering;
using Queryable.Interfaces;

namespace Queryable.EntityFrameworkCore.Services;

/// <summary>
/// Implementação padrão de <see cref="IPagedQueryService"/>, baseada em
/// <see cref="IQuerySpecApplier"/> para aplicar filtro/ordenação/paginação e em
/// Entity Framework Core para materializar a página já projetada para o DTO.
/// </summary>
/// <param name="querySpecApplier">Serviço do núcleo responsável por aplicar o <see cref="QuerySpec{T}"/>.</param>
/// <param name="limits">
/// Tetos de segurança de filtro composto (<see cref="FilterLimits"/>) usados ao converter o
/// <see cref="RequestQuery"/> em <see cref="QuerySpec{T}"/>. Quando resolvido pelo container de
/// DI, recebe a instância registrada por <c>AddQueryableDynamicFilter</c> (customizada ou não);
/// quando instanciado manualmente sem esse argumento, cai em <see cref="FilterLimits.Default"/>.
/// </param>
public class PagedQueryService(IQuerySpecApplier querySpecApplier, FilterLimits? limits = null) : IPagedQueryService
{
    private readonly FilterLimits _limits = limits ?? FilterLimits.Default;

    /// <inheritdoc />
    public async Task<PagedResult<TDto>> ApplyFilterPaginatedAsync<TEntity, TDto>(
        IQueryable<TEntity> query,
        RequestQuery request,
        Expression<Func<TEntity, TDto>> projection,
        Func<IQueryable<TEntity>, IQueryable<TEntity>>? afterSpec = null,
        CancellationToken ct = default)
        where TEntity : class
        where TDto : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(projection);

        QuerySpec<TEntity> spec = request.ToQuerySpec<TEntity>(_limits);

        return await ExecuteAsync(query, spec, projection, afterSpec, ct);
    }

    public Task<PagedResult<TDto>> ApplyFilterPaginatedAsync<TEntity, TDto>(
        IQueryable<TEntity> query,
        QuerySpec<TEntity> spec,
        Expression<Func<TEntity, TDto>> projection,
        Func<IQueryable<TEntity>, IQueryable<TEntity>>? afterSpec = null,
        CancellationToken ct = default)
        where TEntity : class
        where TDto : class
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(projection);

        return ExecuteAsync(query, spec, projection, afterSpec, ct);
    }

    public Task<PagedResult<TDto>> ApplyFilterPaginatedAsync<TEntity, TDto>(
        IQueryable<TEntity> query,
        QuerySpec<TEntity> spec,
        Func<IQueryable<TEntity>, IQueryable<TEntity>>? afterSpec = null,
        CancellationToken ct = default)
        where TEntity : class
        where TDto : class, IProjectable<TEntity, TDto>
    {
        return ApplyFilterPaginatedAsync(query, spec, TDto.Projection, afterSpec, ct);
    }

    private async Task<PagedResult<TDto>> ExecuteAsync<TEntity, TDto>(
        IQueryable<TEntity> query,
        QuerySpec<TEntity> spec,
        Expression<Func<TEntity, TDto>> projection,
        Func<IQueryable<TEntity>, IQueryable<TEntity>>? afterSpec,
        CancellationToken ct)
        where TEntity : class
        where TDto : class
    {
        IQueryable<TEntity> filtered = querySpecApplier.Apply(query.AsNoTracking(), spec);

        if (afterSpec is not null)
            filtered = afterSpec(filtered);

        if (spec.SkipTotalCount)
        {
            // Sem COUNT: busca um item a mais para saber se existe próxima página (HasNext).
            List<TDto> pagePlusOne = await filtered
                .Skip(QuerySpecApplier.SkipCount(spec.Page, spec.PageSize))
                .Take(spec.PageSize + 1)
                .Select(projection)
                .ToListAsync(ct);

            return pagePlusOne.ToPagedResultWithoutCount(spec.Page, spec.PageSize);
        }

        int totalCount = await filtered.CountAsync(ct);

        List<TDto> items = await querySpecApplier.ApplyPaged(filtered, spec)
            .Select(projection)
            .ToListAsync(ct);

        return items.ToPagedResult(spec.Page, spec.PageSize, totalCount);
    }

    public Task<PagedResult<TDto>> ApplyFilterPaginatedAsync<TEntity, TDto>(
        IQueryable<TEntity> query,
        RequestQuery request,
        Func<IQueryable<TEntity>, IQueryable<TEntity>>? afterSpec = null,
        CancellationToken ct = default)
        where TEntity : class
        where TDto : class, IProjectable<TEntity, TDto>
    {
        return ApplyFilterPaginatedAsync(query, request, TDto.Projection, afterSpec, ct);
    }
}
