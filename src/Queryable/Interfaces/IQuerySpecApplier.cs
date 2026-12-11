using Queryable.DynamicFilter.Core;

namespace Queryable.DynamicFilter.Interfaces;

public interface IQuerySpecApplier
{
    IQueryable<T> Apply<T>(IQueryable<T> query, QuerySpec<T> spec);
    IQueryable<T> ApplyPaged<T>(IQueryable<T> query, QuerySpec<T> spec);
}