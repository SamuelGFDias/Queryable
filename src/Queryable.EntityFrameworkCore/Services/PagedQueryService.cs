using System.Linq.Expressions;
using global::Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Filtering;
using Queryable.DynamicFilter.Interfaces;

namespace Queryable.DynamicFilter.EntityFrameworkCore.Services;

/// <summary>
/// Implementação padrão de <see cref="IPagedQueryService"/>, baseada em
/// <see cref="IQuerySpecApplier"/> para aplicar filtro/ordenação/paginação e em
/// Entity Framework Core para materializar a página já projetada para o DTO.
/// </summary>
public class PagedQueryService : IPagedQueryService
{
    private readonly IQuerySpecApplier querySpecApplier;
    private readonly ISortBuilder? _sortBuilder;
    private readonly FilterLimits _limits;

    /// <summary>Cria o serviço sem suporte a paginação por cursor.</summary>
    /// <param name="querySpecApplier">Serviço do núcleo responsável por aplicar o <see cref="QuerySpec{T}"/>.</param>
    /// <param name="limits">
    /// Tetos de segurança (<see cref="FilterLimits"/>) usados ao converter o <see cref="RequestQuery"/>;
    /// sem o argumento, <see cref="FilterLimits.Default"/>.
    /// </param>
    public PagedQueryService(IQuerySpecApplier querySpecApplier, FilterLimits? limits = null)
        : this(querySpecApplier, null, limits)
    {
    }

    /// <summary>
    /// Cria o serviço com suporte a paginação por cursor (<see cref="ApplyFilterKeysetAsync{TEntity, TDto}(IQueryable{TEntity}, QuerySpec{TEntity}, Expression{Func{TEntity, TDto}}, Func{IQueryable{TEntity}, IQueryable{TEntity}}?, CancellationToken)"/>),
    /// que precisa do <see cref="ISortBuilder"/> para resolver as chaves de ordenação. É o construtor
    /// usado pelo DI.
    /// </summary>
    public PagedQueryService(IQuerySpecApplier querySpecApplier, ISortBuilder? sortBuilder, FilterLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(querySpecApplier);
        this.querySpecApplier = querySpecApplier;
        _sortBuilder = sortBuilder;
        _limits = limits ?? FilterLimits.Default;
    }

    /// <inheritdoc />
    public async Task<KeysetPage<TDto>> ApplyFilterKeysetAsync<TEntity, TDto>(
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

        if (_sortBuilder is null)
            throw new InvalidOperationException(
                "Paginação por cursor exige ISortBuilder: use o construtor PagedQueryService(IQuerySpecApplier, ISortBuilder, FilterLimits?) ou resolva o serviço pelo DI.");

        IReadOnlyList<Queryable.DynamicFilter.Configuration.SortKey> keys = _sortBuilder.ResolveSortKeys<TEntity>(spec.Sort);

        IQueryable<TEntity> filtered = querySpecApplier.Apply(query.AsNoTracking(), spec);
        if (afterSpec is not null)
            filtered = afterSpec(filtered);

        IOrderedQueryable<TEntity> page = KeysetPagination.Apply(filtered, keys, spec.After);

        // Projeta DTO + valores das chaves numa só consulta, para montar o cursor do último item.
        Expression<Func<TEntity, object?[]>> keyValues = KeysetPagination.KeyValuesSelector<TEntity>(keys);
        ParameterExpression x = projection.Parameters[0];
        Expression keysBody = new ReplaceParameter(keyValues.Parameters[0], x).Visit(keyValues.Body);
        var rowProjection = Expression.Lambda<Func<TEntity, KeysetRow<TDto>>>(
            Expression.MemberInit(
                Expression.New(typeof(KeysetRow<TDto>)),
                Expression.Bind(typeof(KeysetRow<TDto>).GetProperty(nameof(KeysetRow<TDto>.Item))!, projection.Body),
                Expression.Bind(typeof(KeysetRow<TDto>).GetProperty(nameof(KeysetRow<TDto>.Keys))!, keysBody)),
            x);

        List<KeysetRow<TDto>> rows = await page
            .Take(spec.PageSize + 1)
            .Select(rowProjection)
            .ToListAsync(ct);

        bool hasNext = rows.Count > spec.PageSize;
        if (hasNext)
            rows.RemoveAt(rows.Count - 1);

        return new KeysetPage<TDto>
        {
            Items = rows.ConvertAll(r => r.Item),
            NextCursor = hasNext ? KeysetPagination.EncodeCursor(rows[^1].Keys) : null,
            PageSize = spec.PageSize,
        };
    }

    private sealed class KeysetRow<TDto>
    {
        public TDto Item { get; set; } = default!;
        public object?[] Keys { get; set; } = [];
    }

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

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

        long totalCount = await filtered.LongCountAsync(ct);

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
