using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.Extensions;
using Xunit;

namespace Queryable.Tests;

/// <summary>Mudanças de contrato da 11.0.</summary>
public class Versao11Tests
{
    [Fact]
    public void PageMeta_TotalCountAcimaDeInt_CalculaTotalPagesSemOverflow()
    {
        var meta = new PageMeta { Page = 1, PageSize = 10, TotalCount = 30_000_000_005L };

        Assert.Equal(3_000_000_001L, meta.TotalPages);
        Assert.True(meta.HasNext);
    }

    [Fact]
    public void ToPagedResultWithoutCount_NaoAlteraAListaRecebida()
    {
        int[] itens = [1, 2, 3];

        PagedResult<int> page = itens.ToPagedResultWithoutCount(1, 2);

        Assert.Equal([1, 2], page.Items);
        Assert.True(page.Meta.HasNext);
        Assert.Equal([1, 2, 3], itens);
    }

    [Fact]
    public void PagedResult_EhImutavel_ComWith()
    {
        PagedResult<int> page = new[] { 1 }.ToPagedResult(1, 10, 1);
        PagedResult<int> outra = page with { Meta = page.Meta with { Page = 2 } };

        Assert.Equal(1, page.Meta.Page);
        Assert.Equal(2, outra.Meta.Page);
    }
}
