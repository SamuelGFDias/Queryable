# Setup inicial do Queryable.DynamicFilter

Passo a passo para adicionar a biblioteca a uma API ASP.NET Core (.NET 10). Os exemplos usam o
domínio `Produto`/`Categoria` do README; troque pelos tipos do projeto.

## 1. Instalar

```bash
dotnet add package Queryable.DynamicFilter
# Só se a fonte de dados for EF Core e você quiser o serviço de paginação pronto:
dotnet add package Queryable.DynamicFilter.EntityFrameworkCore
```

- Não fixe `--version`: os dois pacotes saem sempre juntos, com o mesmo número, e o comando sem
  versão resolve a última.
- Se o projeto usa gestão central de pacotes (`Directory.Packages.props` com
  `ManagePackageVersionsCentrally`), a versão vai no `<PackageVersion>` do props e o
  `<PackageReference>` do `.csproj` fica sem `Version`. Mantenha as duas entradas com o mesmo número.
- O núcleo não depende de EF Core e funciona sobre qualquer `IQueryable<T>`.

## 2. Registrar no DI (`Program.cs`)

```csharp
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.EntityFrameworkCore.Extensions; // só com o pacote EF Core

// (a) Só o núcleo, limites padrão:
builder.Services.AddQueryableDynamicFilter();

// (b) EF Core, limites padrão (já chama AddQueryableDynamicFilter() por dentro):
builder.Services.AddQueryableDynamicFilterEfCore();

// (c) EF Core com limites customizados (Options pattern: ordem livre, desde a 11.0):
builder.Services.AddQueryableDynamicFilterEfCore(limits =>
{
    limits.MaxPageSize = 500;
    limits.MaxNodes = 200;
});
// ou da configuração:
builder.Services.Configure<FilterLimits>(builder.Configuration.GetSection("Queryable:Limits"));

// Erros de entrada como 400 com ProblemDetails (errorCode/field):
builder.Services.AddQueryableProblemDetails();
// ... e no pipeline:
app.UseExceptionHandler();
```

Em projetos na 10.x, a sobrecarga configurada tinha que vir **antes** de
`AddQueryableDynamicFilterEfCore()`; na 11.0 a ordem não importa.

`FilterLimits` (namespace `Queryable.DynamicFilter.Filtering`) tem estes tetos (há também `MaxSortFields` = 10 e `MaxQuantifierDepth` = 2):

| Limite | Default | Protege |
| --- | --- | --- |
| `MaxDepth` | 6 | aninhamento de grupos/`not` em filtro composto |
| `MaxNodes` | 100 | total de nós de um filtro composto |
| `MaxExpressionLength` | 4096 | tamanho da string `filter=` / `FilterExpression` |
| `MaxInItems` | 200 | itens numa lista `in` de filtro composto |
| `MaxPageSize` | 1000 | `pageSize` máximo aceito |

### Limites em corpo JSON

Na 11.0, os limites configurados chegam sozinhos às `JsonOptions` do MVC e do Minimal API. Em
projetos na 10.x, quem recebia filtro composto em JSON com limites **maiores** que os defaults
precisava registrar `AddQueryableFilterLimits` nas `JsonOptions` à mão.

## 3. Escolher o caminho de integração

### Caminho A — `[FromQuery] QuerySpec<T>` (controllers)

Registre o model binder (só é preciso para `QuerySpec<T>`):

```csharp
builder.Services.AddControllers(options =>
{
    options.ModelBinderProviders.Insert(0, new QuerySpecModelBinderProvider());
});
```

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Interfaces;

[ApiController]
[Route("api/produtos")]
public class ProdutosController(AppDbContext context, IQuerySpecApplier applier) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<ProdutoDto>>> Get([FromQuery] QuerySpec<Produto> spec, CancellationToken ct)
    {
        IQueryable<Produto> filtered = applier.Apply(context.Set<Produto>().AsNoTracking(), spec);

        int total = spec.SkipTotalCount ? 0 : await filtered.CountAsync(ct);   // entre Apply e ApplyPaged

        List<ProdutoDto> items = await applier.ApplyPaged(filtered, spec)
            .Select(p => new ProdutoDto { Id = p.Id, Nome = p.Nome, Preco = p.Preco })
            .ToListAsync(ct);

        return Ok(items.ToPagedResult(spec.Page, spec.PageSize, total));
    }
}
```

Pontos a saber no Caminho A:

- O binder trata como **reservadas** as chaves `page`, `pageSize`, `sort`, `skipTotalCount` e
  `filter`. **Qualquer outra chave** da query string vira filtro. Um parâmetro alheio no mesmo
  endpoint (ex.: `?api-version=2`) vai ser lido como campo e falhar com "não é pesquisável".
- Erro de sintaxe em `filter=` e limite estourado já viram `400` pelo binder (com `[ApiController]`).
  Campo inexistente e valor inválido **não**: eles estouram dentro de `Apply` (ver passo 5).
- A forma `?Filters[nome]=ana`, que o Swagger UI gera, também é aceita.
- **Minimal API** não usa model binder do MVC. Monte o spec à mão:
  ```csharp
  app.MapGet("/api/produtos", async (HttpContext http, AppDbContext db, IQuerySpecApplier applier, FilterLimits limits) =>
  {
      QuerySpec<Produto> spec = QuerySpecModelBinder<Produto>.BuildSpec(http.Request.Query, limits);
      // ... mesmo fluxo Apply -> CountAsync -> ApplyPaged
  });
  ```
  `BuildSpec` **lança** `FilterExpressionSyntaxException`/`FilterLimitExceededException` em vez de
  devolver erro de modelo; trate no passo 5.

### Caminho B — `RequestQuery` + `IPagedQueryService` (recomendado com EF Core)

Não precisa de model binder: `RequestQuery` é um POCO comum.

```csharp
using Microsoft.AspNetCore.Mvc;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;

[ApiController]
[Route("api/produtos")]
public class ProdutosController(AppDbContext context, IPagedQueryService paged) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<ProdutoDto>>> Get([FromQuery] RequestQuery request, CancellationToken ct)
    {
        PagedResult<ProdutoDto> result = await paged.ApplyFilterPaginatedAsync(
            context.Set<Produto>(),
            request,
            p => new ProdutoDto { Id = p.Id, Nome = p.Nome, Preco = p.Preco },
            afterSpec: q => string.IsNullOrWhiteSpace(request.Sort) ? q.OrderByDescending(p => p.CriadoEm) : q,
            ct: ct);

        return Ok(result);
    }
}
```

- `AsNoTracking` é aplicado automaticamente.
- `afterSpec` roda depois do filtro/ordenação e antes da contagem/paginação: é o lugar de regras
  de escopo (multi-tenant, usuário logado), `Include` e ordenação padrão **condicional**.
- Use sempre o argumento nomeado `afterSpec:`; passar posicionalmente pode deixar a chamada
  ambígua entre as duas sobrecargas.
- Campos de `RequestQuery`: `QueryFilter` (pares `campo__op=valor`; com `in`, use `;` como
  separador e garanta pelo menos um `;`), `FilterExpression` (mini-linguagem), `Filter` (árvore
  JSON, para POST com corpo), `Sort`, `Page`, `PageSize`, `SkipTotalCount`.
- Projeção reaproveitável: o DTO pode implementar `IProjectable<TEntity, TDto>` (membro estático
  `Projection`) e a chamada usa `ApplyFilterPaginatedAsync<Produto, ProdutoDto>(query, request, afterSpec: ..., ct: ct)`.
  Isso obriga o assembly dos DTOs a referenciar o das entidades; se não puder, mantenha a projeção
  explícita numa classe estática da camada de aplicação.

## 4. Fechar a superfície exposta (não pule)

Na 11.0, sem configuração, só as propriedades **escalares da raiz** da entidade são filtráveis e
ordenáveis (números, texto, datas, `bool`, `Guid`, enums). Navegações e coleções exigem
`For(...)` (ou `ExposeAll()`, que volta ao comportamento da 10.x, em que toda propriedade pública
e as navegações até 5 níveis eram expostas). `[Queryable("alias")]` só renomeia. Mesmo só com a
raiz, um escalar sensível (hash de senha, documento, valor interno) fica exposto: para cada
entidade, pergunte à pessoa e configure:

```csharp
using Queryable.DynamicFilter.Configuration;

public class ProdutoQueryConfiguration : QueryableConfiguration<Produto>
{
    public ProdutoQueryConfiguration()
    {
        For(p => p.Nome);
        For(p => p.Preco).As("valor");
        For(p => p.Categoria.Nome).As("categoria");
        For(p => p.CriadoEm).SortOnly();          // ordena, mas não filtra
        For(p => p.CodigoInterno).FilterOnly();   // filtra, mas não ordena
        ForSort(p => p.NomeSocial ?? p.Nome).As("nomeExibicao"); // ordenação por expressão; As() obrigatório
        OnlyMapped();                              // nada além do declarado acima fica exposto
    }
}
```

```csharp
builder.Services.AddQueryableConfiguration<ProdutoQueryConfiguration>();
// ou todas de um assembly:
builder.Services.AddQueryableConfigurationsFromAssembly(typeof(ProdutoQueryConfiguration).Assembly);
```

- Sem `OnlyMapped()`, a configuração é só aditiva; `Ignore(p => p.Campo)` remove um campo
  específico.
- Chamadas a `For`/`Ignore`/`OnlyMapped`/`ForSort` ficam no construtor.
- Configuração fluente é preferível a `[Queryable]` quando o projeto de domínio não deve
  referenciar o pacote.
- Coleções não são filtráveis diretamente; para filtrar/ordenar por quantidade de itens:
  `For(c => c.Produtos.Count).As("qtd_produtos")`. Para `any`/`all` sobre os itens, exponha a
  coleção: `For(c => c.Produtos)`.
- Navegação usada pelo frontend: `For(p => p.Categoria.Nome)` (alias `categoria.nome`) ou com
  `As(...)`.

## 5. Transformar erros de entrada em `400`

Na 11.0, todo erro de entrada do cliente é `QueryableException` (deriva de `ArgumentException`),
com `ErrorCode` estável e `Field`. O registro abaixo responde `400` com `ProblemDetails` e deixa
passar as exceções que não vieram da biblioteca (não mascara bug do próprio código):

```csharp
builder.Services.AddQueryableProblemDetails();
// ...
app.UseExceptionHandler();
```

Códigos: `field_not_filterable`, `field_not_sortable`, `collection_not_scalar`, `invalid_value`,
`invalid_query_filter`, `filter_syntax`, `limit_exceeded`, `page_out_of_range`,
`operator_not_supported`. O binding do Minimal API lança `BadHttpRequestException` (400) com a
`QueryableException` dentro, e o mesmo handler trata.

Em projetos na 10.x, os erros eram `ArgumentException` (código via `ex.GetQueryableErrorCode()`
desde a 10.13.0) e operador incompatível era `NotSupportedException`; trate com
`catch (ArgumentException)` em volta da chamada à biblioteca.

## 6. Conferir

- `dotnet build` limpo e testes passando.
- Requisições de exemplo:
  ```http
  GET /api/produtos?ativo=true&valor__gte=100&sort=-valor,nome&page=1&pageSize=20
  GET /api/produtos?categoriaId__in=1,2,3
  GET /api/produtos?filter=not ativo=false
  GET /api/produtos?campoInexistente=1     # 400
  GET /api/produtos?pageSize=5000          # 400
  ```
- Se houve `OnlyMapped()`, confirme que um campo não declarado responde `400`.
