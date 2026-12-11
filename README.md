# Queryable.DynamicFilter

[![NuGet](https://img.shields.io/nuget/v/Queryable.DynamicFilter.svg)](https://www.nuget.org/packages/Queryable.DynamicFilter)
[![Publish to NuGet](https://github.com/SamuelGFDias/Queryable/actions/workflows/publish.yml/badge.svg)](https://github.com/SamuelGFDias/Queryable/actions/workflows/publish.yml)

> **Vindo da 10.x?** A 11.0 tem quebras: namespace `Queryable.DynamicFilter`, só os escalares da raiz expostos por padrão, erros como `QueryableException`, `PagedResult` imutável. O passo a passo está no [guia de migração](https://github.com/SamuelGFDias/Queryable/blob/main/skills/queryable-dynamicfilter/references/migracao.md#10130--1100).

Filtro, ordenação e paginação dinâmicos para APIs ASP.NET Core, dirigidos por query string. Em vez de escrever um `if` para cada combinação de filtro possível, o cliente da API envia `campo__operador=valor` e a biblioteca monta a `Expression<Func<T, bool>>` correspondente em cima do seu `IQueryable<T>` — funciona com Entity Framework Core, mas não depende dele.

## Os dois pacotes

| Pacote | O que faz | Quando usar |
| --- | --- | --- |
| `Queryable.DynamicFilter` | Núcleo: constrói filtro (`IFilterBuilder`), ordenação (`ISortBuilder`) e aplica os dois sobre qualquer `IQueryable<T>` (`IQuerySpecApplier`). Sem dependência de EF Core. | Você quer montar a página manualmente, ou sua fonte de dados não é EF Core (qualquer provider LINQ). |
| `Queryable.DynamicFilter.EntityFrameworkCore` | Adiciona `IPagedQueryService`: filtro + ordenação + `CountAsync` + projeção para DTO + paginação em uma única chamada assíncrona. Depende de `Microsoft.EntityFrameworkCore` e referencia o núcleo. | Sua fonte de dados é EF Core e você quer o fluxo pronto de ponta a ponta, incluindo a contagem total. |

## Instalação

```bash
dotnet add package Queryable.DynamicFilter
```

Se você usa EF Core e quer o serviço de paginação pronto, instale também:

```bash
dotnet add package Queryable.DynamicFilter.EntityFrameworkCore
```

## Skill para assistente de código (setup e migração)

O repositório traz uma skill em [`skills/queryable-dynamicfilter`](https://github.com/SamuelGFDias/Queryable/tree/main/skills/queryable-dynamicfilter) que guia um assistente como o Claude Code em dois trabalhos: **setup inicial** da biblioteca num projeto ASP.NET Core (instalação, DI, escolha entre `QuerySpec<T>` e `RequestQuery`, restrição dos campos expostos, erros como `400`) e **migração** de um projeto que usa uma versão anterior, com as mudanças de comportamento versão a versão desde a `10.1.0`.

Para usar no Claude Code, copie a pasta para `.claude/skills/` do seu projeto (ou para `~/.claude/skills/`, para valer em todos):

```bash
base=https://raw.githubusercontent.com/SamuelGFDias/Queryable/main/skills/queryable-dynamicfilter
dest=.claude/skills/queryable-dynamicfilter
mkdir -p "$dest/references"
curl -fsSL "$base/SKILL.md" -o "$dest/SKILL.md"
curl -fsSL "$base/references/setup.md" -o "$dest/references/setup.md"
curl -fsSL "$base/references/migracao.md" -o "$dest/references/migracao.md"
```

Depois, é só pedir algo como "configura o Queryable.DynamicFilter neste projeto" ou "atualiza o Queryable.DynamicFilter para a última versão". No claude.ai, a mesma pasta compactada em `.zip` pode ser enviada como skill.

## Setup / DI

Núcleo — registra `IFilterBuilder`, `ISortBuilder` e `IQuerySpecApplier` como `Scoped` (idempotente: chamadas repetidas não sobrescrevem registros já feitos):

```csharp
using Queryable.DynamicFilter.Extensions;

builder.Services.AddQueryableDynamicFilter();
```

EF Core — já chama `AddQueryableDynamicFilter()` internamente e adiciona `IPagedQueryService`:

```csharp
using Queryable.DynamicFilter.EntityFrameworkCore.Extensions;

builder.Services.AddQueryableDynamicFilterEfCore();

// ou, com limites de segurança customizados (ver "Limites de segurança"):
builder.Services.AddQueryableDynamicFilterEfCore(limits => limits.MaxPageSize = 200);
```

Erros de entrada do cliente (campo inexistente, valor inválido, sintaxe, limite) como `400` com `ProblemDetails`, `errorCode` e `field` (ver [Códigos de erro](#códigos-de-erro)):

```csharp
builder.Services.AddQueryableProblemDetails();
// ...
app.UseExceptionHandler();
```

Os limites também podem vir da configuração (Options pattern), em qualquer ordem em relação às chamadas acima:

```csharp
builder.Services.Configure<FilterLimits>(builder.Configuration.GetSection("Queryable:Limits"));
```

Se você vai usar o **Caminho A** (binding automático de `QuerySpec<T>` a partir da query string, veja abaixo), registre também o model binder:

```csharp
using Queryable.DynamicFilter.Extensions;

builder.Services.AddControllers(options =>
{
    options.ModelBinderProviders.Insert(0, new QuerySpecModelBinderProvider());
});
```

Esse binder só é necessário para `QuerySpec<T>` recebido via `[FromQuery]`. Se você usa `RequestQuery` (Caminho B), não precisa dele — `RequestQuery` é um POCO simples e é resolvido pelo model binder padrão do ASP.NET Core.

## Sintaxe da query string

Formato de cada filtro: `campo__operador=valor`. Sem o sufixo `__operador` (ex.: `?nome=ana`), o comportamento é `eq`.

| Operador | Significado |
| --- | --- |
| `eq` | Igual (padrão quando nenhum operador é informado) |
| `neq` | Diferente |
| `gt` | Maior que |
| `lt` | Menor que |
| `gte` | Maior ou igual |
| `lte` | Menor ou igual |
| `contains` | Contém — apenas para `string` |
| `startswith` | Começa com — apenas para `string` |
| `endswith` | Termina com — apenas para `string` |
| `icontains`, `istartswith`, `iendswith` | Iguais aos três acima, ignorando maiúsculas/minúsculas (`LOWER(...)` no SQL) |
| `in` | Pertence a uma lista separada por vírgula |
| `nin` | Não pertence à lista (`NOT IN`) |
| `isnull` | `isnull=true` (é nulo) ou `isnull=false` (não é nulo) — só em campos anuláveis |

Propriedades aninhadas usam ponto: `categoria.nome` (desde a 11.0, só quando a navegação está exposta; ver [Quais campos são pesquisáveis](#quais-campos-são-pesquisáveis-leia-isto)). Ordenação usa `sort`, com `-` para descendente e vírgula para múltiplos campos. Paginação usa `page` e `pageSize`; `skipTotalCount=true` pula o `COUNT`.

```http
GET /api/produtos?ativo=true
GET /api/produtos?valor__gte=100&valor__lte=1000
GET /api/produtos?nome__contains=notebook
GET /api/produtos?categoria.nome__eq=Perifericos
GET /api/produtos?categoriaId__in=1,2,3
GET /api/produtos?categoriaId__nin=4,5
GET /api/produtos?nome__istartswith=note
GET /api/produtos?nomeSocial__isnull=false
GET /api/produtos?sort=-valor,nome
GET /api/produtos?page=2&pageSize=20
GET /api/produtos?ativo=true&categoria.nome__contains=tech&valor__gt=50&sort=-criadoEm,nome&page=1&pageSize=10
GET /api/produtos?skipTotalCount=true
```

## Quais campos são pesquisáveis (leia isto)

> **Desde a 11.0, sem configuração, só as propriedades escalares da raiz são filtráveis e ordenáveis**: números, texto, datas, `bool`, `Guid`, enums e os anuláveis deles, declarados no próprio tipo. Navegações (`categoria.nome`) e coleções (`produtos`) só entram quando você as expõe.

Na 10.x, toda propriedade pública do tipo e das navegações (recursivamente) era consultável por quem chama o endpoint, o que tornava qualquer navegação adicionada à entidade uma superfície nova da API sem ninguém perceber. Agora a exposição de navegação é explícita:

```csharp
public class ProdutoQueryConfiguration : QueryableConfiguration<Produto>
{
    public ProdutoQueryConfiguration()
    {
        For(p => p.Categoria.Nome).As("categoria"); // expõe só este caminho da navegação
    }
}
```

Para voltar ao comportamento da 10.x num tipo, chame `ExposeAll()` na configuração dele. Para a aplicação inteira:

```csharp
builder.Services.AddQueryableDefaultExposure(QueryableExposure.All);
```

Um tipo pode sobrepor o padrão global com `Expose(QueryableExposure.RootScalars)`. Mesmo com exposição só da raiz, uma propriedade escalar sensível (`SenhaHash`) continua exposta: esconda com `Ignore(...)` ou passe a lista explícita com `OnlyMapped()` (ver [Configuração fluent](#configuração-fluent)). O atributo `[Queryable("alias")]` só renomeia, não expõe nem esconde.

```csharp
using Queryable.DynamicFilter.Attributes;

public class Produto
{
    public Guid Id { get; set; }

    public string Nome { get; set; } = string.Empty;

    [Queryable("valor")]
    public decimal Preco { get; set; }

    public bool Ativo { get; set; }

    public DateTime CriadoEm { get; set; }

    public int CategoriaId { get; set; }

    public Categoria Categoria { get; set; } = default!;
}

public class Categoria
{
    public int Id { get; set; }

    public string Nome { get; set; } = string.Empty;
}
```

Aqui, `Preco` só é alcançável pelo alias `valor` (`valor__gte=100`) — sem o atributo ainda seria alcançável como `preco__gte=100`, mas com o alias definido o nome de exposição passa a ser o do alias. Todas as demais propriedades (`Nome`, `Ativo`, `CriadoEm`, `CategoriaId`, `Categoria.Nome`, `Categoria.Id`) são pesquisáveis pelo próprio nome, sem precisar de anotação — a correspondência é case-insensitive.

## Configuração fluent

Anotar a entidade de domínio com `[Queryable]` obriga o projeto de Domínio a referenciar o pacote `Queryable.DynamicFilter` só para declarar um alias — inverte a direção de dependência que uma Clean/Onion Architecture normalmente exige (Domínio não deveria depender de nada). A configuração fluent resolve isso: os aliases são declarados numa classe fora do Domínio (tipicamente perto da API ou da Infra), derivada de `QueryableConfiguration<TEntity>`.

```csharp
using Queryable.DynamicFilter.Configuration;

public class ProdutoQueryConfiguration : QueryableConfiguration<Produto>
{
    public ProdutoQueryConfiguration()
    {
        // Colapsa um caminho aninhado num alias plano — "categoria" resolve para Categoria.Nome.
        For(p => p.Categoria.Nome).As("categoria");

        // Sem As(...), o caminho fica registrado sob o alias padrão (nomes das propriedades
        // em minúsculo, separados por ponto) — equivalente a For(p => p.Ativo).As("ativo").
        For(p => p.Ativo);

        // Remove do mapa o alias automático correspondente a este caminho.
        Ignore(p => p.CriadoEm);

        // Opt-in: a partir daqui, só os aliases declarados com For(...) acima continuam
        // consultáveis para Produto — tudo o mais que a reflexão mapearia automaticamente
        // (incluindo CategoriaId, Categoria.Id etc.) deixa de existir no mapa.
        OnlyMapped();
    }
}
```

### Ordenação padrão: `DefaultSort(...)`

Sem `sort` na requisição, a biblioteca ordena por `OrderBy(x => 0)` — o suficiente para `Skip`/`Take` serem aceitos, mas sem ordem estável entre páginas. `DefaultSort(...)` declara a ordenação usada quando o cliente não pede nenhuma, uma chamada por chave, na ordem:

```csharp
public class ProdutoQueryConfiguration : QueryableConfiguration<Produto>
{
    public ProdutoQueryConfiguration()
    {
        DefaultSort(p => p.CriadoEm, descending: true);
        DefaultSort(p => p.Id); // desempate por chave única
    }
}
```

Com `sort` na requisição, o `DefaultSort` é ignorado (o `sort` do cliente vale sozinho). Isso substitui o padrão antigo de ordenação condicional dentro do `afterSpec` (ver [Armadilha: ordenação em `ApplyFilterPaginatedAsync`](#armadilha-ordenação-em-applyfilterpaginatedasync)). A expressão é qualquer cadeia de propriedades ou cálculo que o provider traduza, e não precisa ser filtrável nem ordenável pelo cliente.

As chamadas a `For(...)`, `Ignore(...)`, `OnlyMapped()` e `DefaultSort(...)` devem ocorrer no construtor da classe derivada — a configuração roda uma única vez, na inicialização da aplicação.

### Filtrar ou ordenar pela quantidade de itens de uma coleção

Uma propriedade de coleção (`Categoria.Produtos`) não é filtrável nem ordenável diretamente — ver [Limitações e armadilhas conhecidas](#limitações-e-armadilhas-conhecidas). Mas é possível filtrar ou ordenar pela **quantidade** de itens, mapeando `Count` como se fosse uma propriedade escalar comum:

```csharp
public class CategoriaQueryConfiguration : QueryableConfiguration<Categoria>
{
    public CategoriaQueryConfiguration()
    {
        For(c => c.Produtos.Count).As("qtd_produtos");
    }
}
```

```
GET /api/categorias?qtd_produtos__gte=2
GET /api/categorias?sort=-qtd_produtos
```

Isso funciona porque `Count` é uma propriedade (de `ICollection<T>`), não uma chamada de método — o extrator de caminhos aceita cadeia de propriedades normalmente, sem tratamento especial. Contra o pacote EF Core, a expressão resultante é traduzida para SQL como uma subconsulta correlacionada (`SELECT COUNT(*) FROM Produtos WHERE ...`); o comportamento está coberto contra SQLite in-memory em `tests/Queryable.EntityFrameworkCore.Tests/ColecaoTests.cs` e, para a árvore de expressão em memória, em `tests/Queryable.Tests/ColecaoTests.cs`.

Este é o **único** recurso de coleção suportado hoje. `For(c => c.Produtos.Any(p => p.Ativo))` é rejeitado pelo extrator de caminhos (`ArgumentException`, chamada de método não é uma cadeia de propriedades) — filtrar pelos itens de uma coleção (`any`/`all`) não existe ainda; ver a proposta em aberto `docs/proposta-quantificadores-colecao.md`.

### Filtrar ≠ ordenar: FilterOnly(), SortOnly() e ForSort()

`WHERE` roda sobre a tabela toda e aceita `contains`/`in`/composição booleana; `ORDER BY` percorre só a página resultante — os dois têm perfil de risco diferente, e em alias de navegação sensível "pode ordenar" nem sempre deveria significar "pode pesquisar" (ex.: permitir `sort=paciente.cpf` sem permitir `paciente.cpf__contains=`). `For(...)` sem qualificador continua liberando os dois usos, como sempre; `FilterOnly()`/`SortOnly()` restringem um alias a um só lado, e `ForSort(...)` cobre o caso em que a chave de ordenação não é uma propriedade simples, e sim uma expressão (coalesce, concatenação, cálculo):

```csharp
using Queryable.DynamicFilter.Configuration;

public class PacienteQueryConfiguration : QueryableConfiguration<Paciente>
{
    public PacienteQueryConfiguration()
    {
        // Só WHERE — este alias nunca aparece para SortBuilder.
        For(p => p.Cpf).FilterOnly();

        // Só ORDER BY — este alias nunca aparece para FilterBuilder.
        For(p => p.DataNascimento).SortOnly();

        // Encadeável com As(), em qualquer ordem.
        For(p => p.Categoria.Nome).As("categoria").FilterOnly();

        // Ordenação por expressão arbitrária: NomeSocial se preenchido, senão Nome.
        // As(...) é obrigatório aqui — não há alias padrão para derivar de uma expressão.
        ForSort(p => p.NomeSocial ?? p.Nome).As("nomeExibicao");
    }
}
```

| Alias | Filtro (`WHERE`) | Ordenação (`ORDER BY`) |
| --- | --- | --- |
| `For(...)` sem qualificador | sim | sim |
| `For(...).FilterOnly()` | sim | não |
| `For(...).SortOnly()` | não | sim |
| `ForSort(...).As(...)` | **nunca** | sim |

O qualificador vale **pelo caminho da propriedade, não pelo nome do alias**: `For(p => p.Preco).SortOnly()` sem `As(...)` remove `preco` do mapa de filtro — e remove também qualquer alias automático que aponte para o mesmo caminho, inclusive o vindo de `[Queryable("valor")]` e o aninhado (`categoria.nome` para `For(p => p.Categoria.Nome).SortOnly()`). Não é preciso renomear com `As(...)` para a restrição valer; a comparação é estrutural, pela cadeia de `PropertyInfo`, a mesma usada por `Ignore(...)`.

`ForSort(...)` nunca é filtrável — não existe `.FilterOnly()`/`.SortOnly()` para ele, e ele também não vale em `filter=`/`QueryFilter`: a árvore de filtro composto e o `QueryFilter` legado resolvem aliases exclusivamente pelo mapa de caminhos de propriedade (`GetPaths<T>(QueryableUsage.Filter)`), nunca por `GetSortExpressions<T>()`.

`ForSort<TKey>` é genérico em `TKey` de propósito, não `Expression<Func<T, object>>`: um `Convert` para `object` quebraria a tradução do `OrderBy` para SQL em providers como o EF Core (provado contra SQLite na suíte EF). Chamar `ForSort(...)` sem encadear `.As(alias)` lança `InvalidOperationException` ao registrar a configuração — não há como derivar um alias textual de uma expressão arbitrária.

> **Armadilha: `new SortBuilder()`/`new FilterBuilder()` sem argumentos usam um provider sem `registry`.** O construtor sem parâmetros de ambos usa uma instância padrão de `ReflectionPropertyPathProvider` criada sem `QueryableConfigurationRegistry` — toda a configuração fluente (incluindo `FilterOnly`/`SortOnly`/`ForSort`) é silenciosamente ignorada, sem erro. Resolvendo pelo DI (`AddQueryableDynamicFilter`) isso já vem certo; quem instancia os builders manualmente precisa passar `new ReflectionPropertyPathProvider(registry)` explicitamente.

### Registro no DI

```csharp
using Queryable.DynamicFilter.Extensions;

builder.Services.AddQueryableDynamicFilter();
builder.Services.AddQueryableConfiguration<ProdutoQueryConfiguration>();

// Ou, para registrar todas as configurações de um assembly de uma vez:
builder.Services.AddQueryableConfigurationsFromAssembly(typeof(ProdutoQueryConfiguration).Assembly);
```

`AddQueryableConfiguration<TConfiguration>` e `AddQueryableConfigurationsFromAssembly` são encadeáveis com `AddQueryableDynamicFilter`, em qualquer ordem entre si. O que importa é a ordem **em relação ao primeiro uso** de `IPropertyPathProvider`/`IFilterBuilder`/`ISortBuilder`: o mapa de caminhos é cacheado por tipo na primeira resolução, então registrar (ou alterar) a configuração de um tipo depois de ele já ter sido consultado não tem efeito.

### Semântica de mesclagem

O mapa final de cada tipo é composto assim, nesta ordem:

| Passo | Efeito |
| --- | --- |
| 1. Mapa automático por reflexão | Todas as propriedades públicas de `TEntity` (e navegações), como hoje — inclui aliases de `[Queryable]`. |
| 2. `Ignore(...)` | Remove do mapa o(s) alias(es) cujo caminho corresponda estruturalmente ao caminho ignorado — a comparação é pela cadeia de `PropertyInfo`, não pelo texto do alias, então `Ignore(p => p.Preco)` remove o alias mesmo que ele venha de `[Queryable("valor")]`. |
| 3. Aliases configurados (`For(...).As(...)`) | Cada alias configurado **sobrescreve** o automático de mesmo nome (ex.: `For(p => p.Categoria.Nome).As("categoria")` substitui o `categoria` que antes apontava só para `Categoria`) e **coexiste** com o alias automático aninhado (`categoria.nome` continua resolvendo, em paralelo a `categoria`) — os dois apontam para o mesmo caminho. Essa coexistência permite migrar o frontend para o novo alias sem quebrar o contrato HTTP num único deploy. O qualificador de uso (`FilterOnly()`/`SortOnly()`, ver [Filtrar ≠ ordenar](#filtrar--ordenar-filteronly-sortonly-e-forsort)) decide em qual mapa — filtro, ordenação, ou os dois — o alias entra; `GetPaths<T>()` sem parâmetro devolve só o que vale nos dois usos. |
| 4. `OnlyMapped()` | Se chamado, descarta tudo que não veio do passo 3 — o mapa final passa a conter **apenas** os aliases declarados via `For(...)` para aquele tipo. Decisão por tipo: outras entidades, configuradas ou não, não são afetadas. |

Sem `OnlyMapped()`, configurar um tipo é estritamente aditivo: nada que já era consultável por reflexão deixa de ser, mesmo depois da configuração fluente entrar em vigor. `OnlyMapped()` é a forma de fechar essa superfície — por exemplo, para impedir que um campo sensível como `SenhaHash` seja filtrável, já que sem ele qualquer propriedade pública continua exposta por padrão (ver aviso na seção anterior).

O atributo `[Queryable]` continua funcionando exatamente como antes — a configuração fluente é aditiva, não o substitui. É possível misturar os dois: uma entidade com `[Queryable("valor")]` em `Preco` e uma `QueryableConfiguration<Produto>` que só colapsa `Categoria.Nome`.

## Caminho A — query string automática com `QuerySpec<T>`

Com o model binder registrado, o controller recebe `QuerySpec<T>` já populado a partir da query string:

```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.Extensions;
using Queryable.DynamicFilter.Interfaces;

[ApiController]
[Route("api/produtos")]
public class ProdutosController(AppDbContext context, IQuerySpecApplier querySpecApplier) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<ProdutoDto>>> Get(
        [FromQuery] QuerySpec<Produto> spec,
        CancellationToken ct)
    {
        IQueryable<Produto> query = context.Set<Produto>();

        IQueryable<Produto> filtered = querySpecApplier.Apply(query, spec);

        int totalCount = spec.SkipTotalCount ? 0 : await filtered.CountAsync(ct);

        List<ProdutoDto> items = await querySpecApplier
            .ApplyPaged(filtered, spec)
            .Select(p => new ProdutoDto
            {
                Id = p.Id,
                Nome = p.Nome,
                Preco = p.Preco
            })
            .ToListAsync(ct);

        return Ok(items.ToPagedResult(spec.Page, spec.PageSize, totalCount));
    }
}
```

`IQuerySpecApplier.Apply` aplica filtro (`Where`) e ordenação (`OrderBy`/`ThenBy`), mas ainda não pagina. `ApplyPaged` aplica `Skip`/`Take`. A contagem (`CountAsync`) precisa acontecer **entre os dois** — sobre o resultado de `Apply`, antes de `ApplyPaged` — porque `ApplyPaged` já corta o conjunto para o tamanho de uma página; contar depois dele daria o total da página atual, não o total do conjunto filtrado.

### Minimal API

`QuerySpec<T>` implementa `BindAsync`, então um parâmetro `QuerySpec<T>` num endpoint de Minimal API é montado da query string sem registrar nada (mesmas regras e mesmos `FilterLimits` do DI que o model binder do MVC):

```csharp
app.MapGet("/produtos", (QuerySpec<Produto> spec, AppDbContext db, IPagedQueryService paged, CancellationToken ct) =>
    paged.ApplyFilterPaginatedAsync<Produto, ProdutoDto>(db.Produtos, spec, ct: ct));
```

Erro de sintaxe em `filter=` ou limite excedido lança `BadHttpRequestException` (status 400) com a `QueryableException` original em `InnerException`: o ASP.NET Core responde `400` mesmo sem tratamento, e com `AddQueryableProblemDetails()` a resposta é um `ProblemDetails` com `errorCode` e `field`. Erros que só aparecem ao aplicar o spec (campo inexistente, valor inválido) seguem a mesma regra de [Códigos de erro](#códigos-de-erro).

## Caminho B — `RequestQuery` + `IPagedQueryService` (recomendado com EF Core)

Requer o pacote `Queryable.DynamicFilter.EntityFrameworkCore`. `RequestQuery` é um modelo achatado — mais fácil de expor em Swagger/OpenAPI do que um `Dictionary<string, string>` — que a biblioteca converte internamente em `QuerySpec<T>`:

```csharp
public class RequestQuery
{
    public string? QueryFilter { get; set; }
    public string? Sort { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public bool SkipTotalCount { get; set; }
}
```

### Formato de `QueryFilter` — regra do separador

`QueryFilter` concatena todos os filtros em uma única string, no formato `campo__operador=valor` (sem sufixo equivale a `eq`). A regra de separação entre pares:

> Os pares são separados por `;` **se a string contiver `;`**; caso contrário, são separados por `,`.

O motivo: o valor do operador `in` já usa vírgula como separador da lista (`id__in=1,2,3`). Se o separador de pares também fosse sempre vírgula, `"id__in=1,2,3,ativo=true"` seria fatiado em `["id__in=1", "2", "3", "ativo=true"]` — e `"2"`/`"3"` não têm `=`, o que lança `ArgumentException`. Por isso, sempre que algum filtro usar `in`, use `;` como separador de pares:

```text
Certo:  "id__in=1,2,3;ativo=true"
Errado: "id__in=1,2,3,ativo=true"
```

Sem `in` na string, vírgula funciona normalmente: `"nome=Notebook,ativo=true"`.

> **Armadilha: `in` via `QueryFilter` exige `;` em algum lugar da string, mesmo com um único filtro.** A regra acima decide o separador olhando só se a string *contém* `;` — não se há mais de um par. Então um `QueryFilter` com um único filtro `in` e sem `;` nenhum cai no separador `,`, e a própria vírgula da lista do `in` é lida como separador de pares, quebrando em pedaços sem `=` e lançando `ArgumentException`. É preciso forçar o `;`, mesmo sem um segundo filtro para separar:
>
> ```text
> Certo:  "categoriaid__in=1,2;"     (ponto-e-vírgula final, mesmo sem segundo filtro)
> Certo:  "categoriaid__in=1,2;ativo=true"
> Errado: "categoriaid__in=1,2"      (vira dois pares inválidos e lança ArgumentException)
> ```

### `ApplyFilterPaginatedAsync` com projeção explícita

```csharp
using Microsoft.AspNetCore.Mvc;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;

[ApiController]
[Route("api/produtos")]
public class ProdutosController(AppDbContext context, IPagedQueryService pagedQueryService) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<ProdutoDto>>> Get(
        [FromQuery] RequestQuery request,
        CancellationToken ct)
    {
        PagedResult<ProdutoDto> result = await pagedQueryService.ApplyFilterPaginatedAsync(
            context.Set<Produto>(),
            request,
            p => new ProdutoDto
            {
                Id = p.Id,
                Nome = p.Nome,
                Preco = p.Preco
            },
            afterSpec: query => query.Where(p => p.Ativo),
            ct: ct);

        return Ok(result);
    }
}
```

A consulta roda com `AsNoTracking` automaticamente. `afterSpec` é uma transformação opcional aplicada **depois** do filtro/ordenação (`Apply`) e **antes** da contagem e da paginação — útil para `Include` adicionais ou regras de segurança (multi-tenant, escopo do usuário logado) que não fazem sentido expor como filtro de query string.

`SkipTotalCount` (em `RequestQuery` ou diretamente em `QuerySpec<T>`) pula o `CountAsync` e retorna `TotalCount = 0`. Vale usar em listagens de alto volume onde o `COUNT` é caro e o cliente não precisa saber o total (ex.: scroll infinito). Nesse modo o serviço busca **um item a mais** que o tamanho da página para preencher `Meta.HasNext` corretamente (o item extra não volta na resposta); `TotalPages` fica `0`.

Já tem um `QuerySpec<T>` montado (por exemplo, vindo de `[FromQuery] QuerySpec<T>` do Caminho A)? `ApplyFilterPaginatedAsync` também aceita `QuerySpec<TEntity>` no lugar de `RequestQuery`, com projeção explícita ou via `IProjectable`:

```csharp
public async Task<IActionResult> Get([FromQuery] QuerySpec<Produto> spec, CancellationToken ct)
    => Ok(await pagedQueryService.ApplyFilterPaginatedAsync(db.Produtos, spec, ProdutoProjections.ToDto, ct: ct));
```

### Armadilha: ordenação em `ApplyFilterPaginatedAsync`

> **Isso custa horas de depuração se não for lido antes.** `QuerySpecApplier.Apply` (chamado internamente por `ApplyFilterPaginatedAsync`, antes de `afterSpec`) sempre termina em `SortBuilder.ApplySort`. Sem `sort` no `RequestQuery`/`QuerySpec<T>`, `ApplySort` devolve `query.OrderBy(x => 0)` — **`OrderBy`, não `ThenBy`.** `OrderBy` descarta qualquer ordenação já aplicada à `query` antes.

> **Desde a 10.13.0, o jeito recomendado é `DefaultSort(...)` na configuração fluent** (ver [Ordenação padrão](#ordenação-padrão-defaultsort)): ele é aplicado no lugar do `OrderBy(x => 0)` quando não há `sort`, sem `afterSpec`. O que segue continua valendo para quem ainda ordena no `afterSpec`.

Consequências práticas:

1. **Ordenação aplicada à `query` antes de chamar `ApplyFilterPaginatedAsync` é silenciosamente descartada.** `context.Set<Produto>().OrderBy(p => p.Nome)` passado como `query` não sobrevive ao `Apply` interno — o `OrderBy(x => 0)` (ou o `OrderBy` do `sort` do cliente) substitui essa ordenação assim que não houver ordenação real vinda da query string.
2. **A ordenação padrão da listagem precisa ser feita dentro do `afterSpec`**, que roda depois do `Apply` interno (filtro + ordenação) e antes da contagem/paginação.
3. **Um `OrderBy` incondicional dentro de `afterSpec` sobrescreve o `sort` que o cliente pediu**, pelo mesmo motivo: `OrderBy` sempre descarta a ordenação anterior, inclusive a que veio de `sort` na query string. O padrão precisa ser condicional:

```csharp
afterSpec: q => string.IsNullOrWhiteSpace(request.Sort)
    ? q.OrderByDescending(p => p.CriadoEm)
    : q
```

4. **`IQuerySpecApplier.Apply` declara retorno `IQueryable<T>`, mas o valor devolvido em runtime é sempre um `IOrderedQueryable<T>`** (produzido por `ApplySort`). Por isso `afterSpec` recebe `IQueryable<T>` — não `IOrderedQueryable<T>` — e não dá para encadear `ThenBy` ali sem um cast explícito para `IOrderedQueryable<T>` primeiro.

Para ordenação padrão **composta** (mais de um campo, ex.: `nomeExibicao` seguido de `criadoem`), o mesmo padrão condicional acima dispensa o `switch` manual sobre o valor de `Sort`: declare a expressão uma vez com `ForSort(...).As(...)` (ver [Filtrar ≠ ordenar](#filtrar--ordenar-filteronly-sortonly-e-forsort)) e deixe o cliente pedi-la por nome; quando o cliente não manda `sort`, o jeito mais simples de aplicar o mesmo default é fixar `Sort = "nomeExibicao"` como valor inicial do `RequestQuery` (em vez de condicional dentro de `afterSpec`) — o próprio `SortBuilder` resolve o alias contra `GetSortExpressions<T>()`. **Em qualquer um dos dois casos, lembre que o fallback `OrderBy(x => 0)` descarta qualquer ordenação anterior silenciosamente — sem erro, sem exceção, a listagem só perde a ordem esperada**, então uma ordenação padrão nunca deve depender de ficar "pendurada" na `query` antes de `Apply`/`ApplyFilterPaginatedAsync`.

## Paginação por cursor (keyset)

`Skip(n)` fica mais lento quanto mais funda a página, e itens inseridos ou removidos entre duas requisições fazem a listagem pular ou repetir linhas. Para listas longas e rolagem infinita, a paginação por cursor começa a próxima página **depois do último item** da anterior, com um `WHERE` sobre as chaves de ordenação:

```csharp
app.MapGet("/produtos/cursor", (QuerySpec<Produto> spec, AppDbContext db, IPagedQueryService paged, CancellationToken ct) =>
    paged.ApplyFilterKeysetAsync<Produto, ProdutoDto>(db.Produtos, spec, ct: ct));
```

```http
GET /produtos/cursor?ativo=true&sort=-criadoEm,id&pageSize=20
GET /produtos/cursor?ativo=true&sort=-criadoEm,id&pageSize=20&after=WyIyMDI0LTA0LTAxVDAwOjAwOjAwIiw0XQ
```

A resposta é um `KeysetPage<T>`: `items`, `nextCursor` (passe em `after` para a próxima página; `null` na última), `hasNext` e `pageSize`. Não há `COUNT` nem número de página. O mesmo filtro e o mesmo `sort` precisam acompanhar o `after` em todas as páginas.

Regras:

- **A ordenação precisa terminar numa chave única** (`sort=-criadoEm,id`), senão itens com o mesmo valor na fronteira entre páginas podem ser pulados. Sem `sort`, vale o `DefaultSort(...)` configurado; sem nenhum dos dois, o método lança `InvalidOperationException`.
- As chaves não podem ser nulas. Tipos aceitos: `string`, `bool`, enums, números, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly` e `TimeSpan`.
- O cursor é um JSON em base64url com os valores das chaves do último item. Ele não é assinado: o cliente consegue ler e alterar, mas só desloca o ponto de partida sobre o mesmo filtro. Cursor malformado é erro de entrada (`ArgumentException`, código `invalid_value`, campo `after`).
- `after` é chave reservada na query string (não vira filtro) e existe também em `RequestQuery.After`.
- Fora do EF Core, `KeysetPagination.Apply(query, keys, after)` e `KeysetPagination.EncodeCursor(...)` (núcleo) fazem o mesmo trabalho sobre qualquer `IQueryable<T>`, com as chaves vindas de `ISortBuilder.ResolveSortKeys<T>(sort)`.
- `PagedQueryService` instanciado à mão precisa do construtor que recebe `ISortBuilder` para suportar cursor; resolvido pelo DI, já recebe.

## `IProjectable<TEntity, TSelf>` — projeção sem repetir a expressão

> **Pré-requisito arquitetural: só use quando o assembly dos DTOs puder referenciar o assembly das entidades.** Implementar `IProjectable<TEntity, TSelf>` no DTO fecha o genérico sobre o tipo da entidade — `ProdutoDto : IProjectable<Produto, ProdutoDto>` obriga o assembly onde `ProdutoDto` mora a referenciar o assembly onde `Produto` mora. Em arquitetura em camadas com um projeto de contratos/DTOs deliberadamente isolado do domínio, isso quebra a fronteira — e a referência vaza transitivamente para tudo que consome esse projeto de contratos. Se esse é o seu caso, pule para a alternativa logo abaixo.

Em vez de passar a expressão de projeção em cada chamada, o próprio DTO pode declará-la como membro estático:

```csharp
using System.Linq.Expressions;
using Queryable.DynamicFilter.Core;

public class ProdutoDto : IProjectable<Produto, ProdutoDto>
{
    public Guid Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public decimal Preco { get; set; }

    public static Expression<Func<Produto, ProdutoDto>> Projection =>
        produto => new ProdutoDto
        {
            Id = produto.Id,
            Nome = produto.Nome,
            Preco = produto.Preco
        };
}
```

E a chamada usa a sobrecarga de dois parâmetros de tipo, sem passar `projection`:

```csharp
PagedResult<ProdutoDto> result = await pagedQueryService.ApplyFilterPaginatedAsync<Produto, ProdutoDto>(
    context.Set<Produto>(),
    request,
    afterSpec: query => query.Where(p => p.Ativo),
    ct: ct);
```

Ganhos sobre um mapeamento resolvido em tempo de execução: `Projection` é um membro `static abstract` (C# 11+), então esquecer de implementá-lo é erro de compilação, não falha em runtime; não há reflexão (`Activator.CreateInstance`, varredura de `GetTypes()`) para descobrir o mapeamento; e, por ser uma `Expression` (não um `Func` já compilado), o provider do EF Core traduz o `Select` para SQL — apenas as colunas usadas pelo DTO trafegam do banco, sem materializar `Produto` inteiro antes de mapear.

`IProjectable` fica declarado no pacote núcleo (`Queryable.DynamicFilter`), não no pacote de EF Core — então o assembly dos DTOs não precisa referenciar Entity Framework só para implementar a interface. Isso resolve o acoplamento com **EF Core**, mas é um eixo diferente do acoplamento com o **domínio**: `IProjectable<Produto, ProdutoDto>` ainda fecha o genérico sobre `Produto`, então o assembly do DTO referencia o assembly da entidade de qualquer forma, EF Core à parte — é exatamente o pré-requisito do início desta seção.

> **Ambiguidade de sobrecarga:** existem duas sobrecargas de `ApplyFilterPaginatedAsync` com a mesma aridade — uma recebe `projection` explícita, outra usa `TDto.Projection` via `IProjectable`. Se você passar `afterSpec` posicionalmente como terceiro argumento (por exemplo, junto com `null` no lugar de uma projeção), o compilador pode não conseguir decidir entre as duas. Use sempre o argumento nomeado `afterSpec:` para desambiguar, como nos exemplos acima.

### Alternativa sem acoplar o assembly dos DTOs ao domínio

Quando o pré-requisito acima não se aplica — DTOs vivem num projeto de contratos que não pode referenciar o domínio —, declare a projeção como `Expression<Func<TEntity, TDto>>` numa classe estática na camada que já referencia os dois lados (tipicamente a camada de aplicação/API) e use a sobrecarga de `ApplyFilterPaginatedAsync` com `projection` explícita, que já existe hoje e é o mesmo caminho usado no exemplo de [`ApplyFilterPaginatedAsync` com projeção explícita](#applyfilterpaginatedasync-com-projeção-explícita):

```csharp
public static class ProdutoProjections
{
    public static Expression<Func<Produto, ProdutoDto>> ToDto =>
        p => new ProdutoDto { Id = p.Id, Nome = p.Nome, Preco = p.Preco };
}
```

```csharp
PagedResult<ProdutoDto> result = await pagedQueryService.ApplyFilterPaginatedAsync(
    context.Set<Produto>(),
    request,
    ProdutoProjections.ToDto,
    ct: ct);
```

Não se perde a garantia do compilador que o `IProjectable` dá — ela só muda de lugar: `projection` é parâmetro **obrigatório** nessa sobrecarga (sem overload que o dispense), então esquecer de passá-lo continua sendo erro de compilação. A diferença é só onde a cobrança mora: na declaração do DTO (`IProjectable`) ou no ponto de chamada (projeção explícita).

## Formato da resposta

Ambos os caminhos devolvem `PagedResult<T>`:

```csharp
public sealed record PagedResult<T>
{
    public IReadOnlyList<T> Items { get; init; } = [];
    public PageMeta Meta { get; init; } = new();
}

public sealed record PageMeta
{
    public int Page { get; init; }
    public int PageSize { get; init; }
    public long TotalCount { get; init; }   // long desde a 11.0 (LongCountAsync)
    public long TotalPages { get; }         // Ceiling(TotalCount / PageSize)
    public bool HasPrevious { get; }        // Page > 1
    public bool HasNext { get; init; }      // Page < TotalPages, ou informado sem contagem
}
```

Os dois são imutáveis: para ajustar, use `with` (`page with { Meta = page.Meta with { Page = 2 } }`).

```json
{
  "items": [
    {
      "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
      "nome": "Notebook",
      "preco": 4599.90
    }
  ],
  "meta": {
    "page": 1,
    "pageSize": 10,
    "totalCount": 42,
    "totalPages": 5,
    "hasPrevious": false,
    "hasNext": true
  }
}
```

## Filtros compostos via JSON (OR, agrupamento e NOT)

Até aqui, tanto a query string (`campo__operador=valor`) quanto `QueryFilter` só combinam condições por `AND` — não há como expressar "nome contém X **ou** preço maior que Y" nesses dois formatos. Para isso, `QuerySpec<T>` e `RequestQuery` têm uma propriedade adicional, `Filter`, do tipo `FilterNode?` (`Queryable.DynamicFilter.Filtering`), que aceita uma árvore de filtro composto vinda de um corpo JSON: `OR`, agrupamento arbitrário e `NOT`.

`FilterNode` é uma hierarquia de records abstrata com três implementações:

| Tipo | Campos | Significado |
| --- | --- | --- |
| `FilterCondition` | `Field`, `Operator`, `Value` | Condição folha — mesma semântica de `campo__operador=valor`. |
| `FilterGroup` | `Logic` (`And`/`Or`), `Children` | Agrupamento de nós filhos, combinados pelo operador lógico indicado. |
| `FilterNot` | `Inner` | Negação lógica do nó interno. |

Os três comparam **por valor, recursivamente** — inclusive `FilterGroup.Children`, elemento a elemento e na ordem (`[a, b]` ≠ `[b, a]`). Duas árvores construídas separadamente com o mesmo conteúdo são `==`, têm o mesmo `GetHashCode()` e servem como chave de `Dictionary`/`HashSet` (útil para cache de predicado compilado). Até `v10.9.0`, `Children` comparava por referência.

A desserialização é feita por `FilterNodeJsonConverter`, já anotado em `FilterNode` via `[JsonConverter(typeof(FilterNodeJsonConverter))]` — não é preciso registrar nada em `JsonSerializerOptions`, o `System.Text.Json.JsonSerializer` padrão já resolve. O polimorfismo é decidido **por presença de campo no objeto JSON, sem discriminador de tipo (`$type`)**:

- objeto com `field` ⇒ `FilterCondition`;
- objeto com `logic` + `children` ⇒ `FilterGroup`;
- objeto com `not` ⇒ `FilterNot`.

Outras regras do conversor:

- `operator` ausente (ou vazio) numa condição assume `"eq"` — mesmo padrão do dicionário.
- Nomes de propriedade JSON (`field`, `operator`, `value`, `logic`, `children`, `not`) e o valor de `logic` (`"and"`/`"or"`) são case-insensitive.
- Uma condição folha na raiz do body — `{ "field": ..., "value": ... }`, sem `logic` em volta — é aceita diretamente, sem precisar embrulhá-la num grupo.

Os operadores aceitos dentro de `operator` são os mesmos já documentados na tabela de [Sintaxe da query string](#sintaxe-da-query-string): `eq`, `neq`, `gt`, `lt`, `gte`, `lte`, `contains` (só `string`) e `in`.

Exemplo de corpo de requisição — produtos cujo nome contenha "notebook" **ou** (preço ≥ 100 **e** ativos), usando o domínio `Produto`/`Categoria` já apresentado acima:

```json
{
  "logic": "or",
  "children": [
    { "field": "nome", "operator": "contains", "value": "notebook" },
    {
      "logic": "and",
      "children": [
        { "field": "preco", "operator": "gte", "value": "100" },
        { "field": "ativo", "value": "true" }
      ]
    }
  ]
}
```

Um controller que recebe `RequestQuery` no corpo (POST, em vez de `[FromQuery]`) repassa o `Filter` normalmente — `ToQuerySpec<T>()` copia a árvore para `QuerySpec<T>.Filter` sem tratamento especial:

```csharp
using Microsoft.AspNetCore.Mvc;
using Queryable.DynamicFilter.Core;
using Queryable.DynamicFilter.EntityFrameworkCore.Interfaces;

[ApiController]
[Route("api/produtos")]
public class ProdutosController(AppDbContext context, IPagedQueryService pagedQueryService) : ControllerBase
{
    [HttpPost("buscar")]
    public async Task<ActionResult<PagedResult<ProdutoDto>>> Buscar(
        [FromBody] RequestQuery request,
        CancellationToken ct)
    {
        PagedResult<ProdutoDto> result = await pagedQueryService.ApplyFilterPaginatedAsync(
            context.Set<Produto>(),
            request,
            p => new ProdutoDto { Id = p.Id, Nome = p.Nome, Preco = p.Preco },
            ct: ct);

        return Ok(result);
    }
}
```

**Regra de combinação com `Filters`/`QueryFilter`:** se `Filter` for nulo, nada muda — só o dicionário (`Filters`) é considerado, exatamente como antes desta funcionalidade existir. Se os dois vierem preenchidos ao mesmo tempo, o predicado final é o `AND` dos dois conjuntos de condições (`AND(Filters, Filter)`) — um nunca sobrescreve o outro. Isso é resolvido por `IFilterBuilder.BuildPredicate<T>(IDictionary<string, string>, FilterNode?)`, chamado internamente por `QuerySpecApplier.Apply`.

> A combinação por `OR`/agrupamento/`NOT` via `Filter` funciona tanto vindo do corpo JSON quanto vindo da mini-linguagem textual (seção seguinte) — as duas alimentam a mesma árvore. Só a query string tradicional (`campo__operador=valor`, que popula `QuerySpec<T>.Filters`) e `QueryFilter` continuam sendo exclusivamente `AND`; quem precisa de `OR`/agrupamento/`NOT` direto na query string usa o parâmetro `filter=`, descrito a seguir.

## Filtros compostos na query string (mini-linguagem)

A porta JSON acima resolve `OR`/agrupamento/`NOT` para quem monta o filtro programaticamente ou consegue enviar corpo de requisição, mas não ajuda quem só tem `GET` disponível. Para isso existe uma mini-linguagem textual pensada para caber num único parâmetro de query string — parênteses, `and`, `or` e `not` direto na URL, sem POST com corpo JSON.

O parâmetro reconhecido é **`filter`** na query string (`QuerySpecModelBinder<T>.BuildSpec` tem um ramo dedicado para ele — nunca cai no fallback que popula `Filters`). Em `RequestQuery`, a propriedade equivalente é **`FilterExpression`** (`string?`). Nos dois casos, o texto é interpretado por `FilterExpressionParser.Parse(string)` (`Queryable.DynamicFilter.Filtering`) e produz a mesma árvore `FilterNode` que a porta JSON gera — passa pelo mesmo compilador `FilterNode → Expression`, sem caminho de compilação separado.

```text
expr       := orExpr
orExpr     := andExpr ( "or" andExpr )*
andExpr    := unary ( "and" unary )*
unary      := "not"? primary
primary    := "(" expr ")" | comparison
comparison := field ( "__" operator )? "=" value
```

Precedência: `not` liga mais forte que `and`, que liga mais forte que `or` — `a or b and c` equivale a `a or (b and c)`, e `not a and b` equivale a `(not a) and b`. Parênteses sobrepõem qualquer precedência.

`and`, `or` e `not` são case-insensitive (`AND`, `And`, `and` são equivalentes) e só contam como palavra-chave quando aparecem como **token isolado fora de aspas** — nunca como substring de um valor não citado. Sem sufixo `__operador` na chave, o operador é `eq`, com os mesmos operadores já documentados em [Sintaxe da query string](#sintaxe-da-query-string).

### Regra de aspas (onde a maioria erra)

Um valor precisa vir entre aspas duplas sempre que contiver espaço, `(`, `)`, `,`, `=`, ou for igual — ignorando maiúsculas/minúsculas — a `and`/`or`/`not`. Dentro de aspas, `\"` é aspa literal e `\\` é barra invertida literal; nenhum outro escape é suportado. Fora de aspas não existe escape: o valor termina no primeiro espaço, `)`, `,` ou fim da string, e aspas abertas e não fechadas antes do fim da expressão são erro de sintaxe.

### Operador `in`

`in` exige uma lista entre parênteses: `id__in=(1,2,3)`. Isso resolve de vez a ambiguidade que existe em `RequestQuery.QueryFilter` (seção acima), onde a vírgula é ao mesmo tempo separador de pares `campo=valor` e separador de itens de `in`, obrigando a trocar o separador de pares para `;`. Cada item da lista segue a mesma regra de aspas de um valor simples: `tag__in=("a b",c)`.

> **Limitação conhecida:** um item de `in` cujo conteúdo resolvido contém uma vírgula literal (só possível quando o item veio entre aspas, ex.: `tag__in=("a, b",c)`) ainda não é suportado — o parser rejeita com um erro claro em vez de gerar um filtro `in` silenciosamente errado (a vírgula ficaria ambígua no CSV que o operador `in` usa internamente).

### Exemplos

| Expressão | Válida? | Por quê |
| --- | --- | --- |
| `nome=joao` | sim | equivale a `nome__eq=joao` |
| `nome__contains=jo and ativo=true` | sim | duas condições combinadas por `AND` |
| `(nome__contains=ana or nome__contains=joao) and ativo=true` | sim | `OR` interno agrupado, `AND` externo |
| `not ativo=false` | sim | negação de uma condição simples |
| `id__in=(1,2,3)` | sim | lista sem ambiguidade de separador |
| `tag__in=("a b",c)` | sim | item entre aspas sem vírgula literal — item único |
| `nome="and joão"` | sim | valor que colide com palavra-chave, escapado com aspas |
| `nome=and joão` | **não** | `and` fora de aspas é lido como palavra-chave, quebra o parse |
| `nome=joão silva` | **não** | espaço fora de aspas termina o valor antes do esperado |
| `(nome=ana` | **não** | parêntese não fechado |
| `nome="joão` | **não** | aspas não fechadas |
| `id__in=1,2,3` | **não** | lista de `in` fora de parênteses — ambígua com separador de campos |
| `tag__in=("a, b",c)` | **não** | item de `in` com vírgula literal dentro das aspas — ver limitação acima |

```http
GET /api/produtos?filter=(nome__contains=ana or nome__contains=joao) and ativo=true
GET /api/produtos?filter=not ativo=false
GET /api/produtos?filter=id__in=(1,2,3)
```

Qualquer erro de sintaxe (parêntese ou aspas não fechados, palavra-chave sem aspas em posição de valor, `in` fora de parênteses, item de `in` com vírgula literal, token sobrando no fim da expressão etc.) lança `FilterExpressionSyntaxException` — especialização de `ArgumentException`, com a propriedade `Position` (1-based, posição aproximada do erro na string de entrada). Via `filter=` em `[FromQuery] QuerySpec<T>` (Caminho A), esse erro — e também um erro de limite (ver [Limites de segurança de filtros compostos](#limites-de-segurança-de-filtros-compostos)) — é capturado por `QuerySpecModelBinder<T>` e vira `400` automaticamente com `[ApiController]`. Chamando `FilterExpressionParser.Parse`/`RequestQueryExtensions.ToQuerySpec<T>()` diretamente (Caminho B), a exceção continua sendo lançada normalmente: sem um middleware de exceção, ela vira 500 no cliente em vez de 400.

**Combinação com a árvore JSON:** em `RequestQuery`, `Filter` (árvore JSON) e `FilterExpression` (mini-linguagem) podem ser preenchidos ao mesmo tempo. Se só um dos dois vier preenchido, `QuerySpec<T>.Filter` recebe esse valor sem alteração; se os dois vierem preenchidos, o predicado final é o `AND` dos dois — `FilterGroup(FilterLogic.And, [Filter, filtro-da-expressão])`, nunca um sobrescreve o outro. `RequestQueryExtensions.ToQuerySpec<T>()` faz essa combinação.

## Filtros sobre coleções: `any` e `all`

Para filtrar a entidade pelos itens de uma coleção (ex.: categorias que têm algum produto ativo), as duas portas de filtro composto aceitam quantificadores. O EF Core traduz para `EXISTS`/`NOT EXISTS`.

Na mini-linguagem, `colecao any (condição)` e `colecao all (condição)`. Os campos dentro dos parênteses são do **item** da coleção, com as mesmas regras de exposição da configuração do tipo do item:

```http
GET /api/categorias?filter=produtos any (ativo=true and preco__gte=100)
GET /api/categorias?filter=produtos all (ativo=true)
GET /api/categorias?filter=produtos any
GET /api/categorias?filter=not (produtos any (ativo=false))
```

`any` sem condição significa "a coleção tem pelo menos um item". `all` exige condição. `any`/`all` só são palavras especiais logo depois de um nome de campo, então `nome=any` continua sendo um filtro comum.

Em JSON, o nó tem `collection` e `any` ou `all`:

```json
{ "collection": "produtos", "any": { "field": "ativo", "value": "true" } }
{ "collection": "produtos", "all": { "logic": "or", "children": [ ... ] } }
{ "collection": "produtos", "any": null }
```

> **Atenção, `all` em coleção vazia é verdadeiro.** É a regra da lógica (e do SQL `NOT EXISTS`): uma categoria sem produtos satisfaz `produtos all (ativo=true)`. Se a intenção é "tem produtos e todos são ativos", combine: `produtos any and produtos all (ativo=true)`.

Quantificadores podem ser aninhados (`pedidos any (itens any (quantidade__gt=10))`) até `FilterLimits.MaxQuantifierDepth` (default 2). A propriedade da coleção precisa estar exposta para filtro no tipo raiz: desde a 11.0, com `For(c => c.Produtos)` ou `ExposeAll()` na configuração do tipo. Os campos do item seguem a exposição do tipo do item (por padrão, os escalares dele).

## Limites de segurança de filtros compostos

As duas portas acima (JSON via `Filter` e mini-linguagem via `filter`/`FilterExpression`) aceitam uma expressão booleana arbitrária vinda de um cliente externo — na prática, um pequeno "programa" que o servidor concorda em executar. Sem teto, uma árvore muito aninhada ou com centenas de nós faz o compilador `FilterNode → Expression` montar uma `Expression` gigante e o banco planejar um `WHERE` desproporcional — negação de serviço tanto na aplicação (tempo/memória de montagem) quanto no banco (tempo de planejamento/execução da query). Não é preciso má-fé: um frontend com bug montando a expressão dentro de um laço já é suficiente.

`FilterLimits` (`Queryable.DynamicFilter.Filtering`) define estes tetos, todos com default:

| Limite | Default | O que protege |
| --- | --- | --- |
| `MaxDepth` | `6` | Profundidade de aninhamento de `FilterGroup`/`FilterNot` na árvore. |
| `MaxNodes` | `100` | Número total de nós (`FilterCondition` + `FilterGroup` + `FilterNot`, somados recursivamente) na árvore. |
| `MaxExpressionLength` | `4096` | Tamanho, em caracteres, da string de entrada da mini-linguagem — verificado antes de tokenizar. |
| `MaxInItems` | `200` | Quantidade de itens na lista CSV de uma condição com `operator: "in"`. |
| `MaxPageSize` | `1000` | Volume da página: `PageSize` acima disso é rejeitado. Os quatro anteriores protegem a *complexidade* do filtro; este protege o *tamanho da resposta*. |
| `MaxSortFields` | `10` | Campos em `sort` (`sort=nome,-preco` tem 2). Sem teto, uma lista arbitrária vira um `ORDER BY` arbitrário. Verificado junto com `MaxPageSize`. |
| `MaxQuantifierDepth` | `2` | Aninhamento de `any`/`all` (cada nível vira uma subconsulta correlacionada). |

### Como configurar

`AddQueryableDynamicFilter` tem uma sobrecarga que recebe um `Action<FilterLimits>` para sobrescrever os defaults, registrando o resultado como `Singleton` (a mesma instância vale para toda a aplicação, resolvida por requisição a partir do DI):

```csharp
using Queryable.DynamicFilter.Extensions;

builder.Services.AddQueryableDynamicFilter(limits =>
{
    limits.MaxDepth = 8;
    limits.MaxNodes = 200;
});
```

### Quando a validação acontece

A validação ocorre **antes** de qualquer compilação para `Expression`:

- `MaxExpressionLength` é verificado sobre a string bruta da mini-linguagem, antes mesmo de tokenizar — uma expressão absurdamente longa é rejeitada por tamanho mesmo que sintaticamente inválida, sem gastar tempo de parsing nela.
- `MaxDepth`, `MaxNodes` e `MaxInItems` são verificados por `FilterLimitValidator.Validate` logo depois que a árvore é montada (ao final de `FilterExpressionParser.Parse`) ou desserializada (`FilterNodeJsonConverter.Read`), sempre antes de o compilador `FilterNode → Expression` de `FilterBuilder` tocar nela.
- `MaxPageSize` é verificado por `FilterLimitValidator.ValidatePageSize` ao final de `QuerySpecModelBinder<T>.BuildSpec` e de `RequestQueryExtensions.ToQuerySpec<T>()` (e, por consequência, em `PagedQueryService`), sobre o `PageSize` já normalizado pelo setter de `QuerySpec<T>` — valores `<= 0` continuam sendo descartados em silêncio (ver [Limitações e armadilhas](#limitações-e-armadilhas-conhecidas)); só o teto superior é erro. Um `QuerySpec<T>` montado à mão e aplicado direto por `IQuerySpecApplier` não passa por essa checagem.

Como consequência, uma árvore que **ao mesmo tempo** excede um limite e referencia um campo inexistente falha pelo limite, não pelo campo — o validador nunca resolve nomes de propriedade (isso é responsabilidade de uma etapa posterior e separada, o compilador), então o único erro possível nesse cenário é `FilterLimitExceededException`.

### A soma das duas origens conta

Em `RequestQuery`, `Filter` (árvore JSON) e `FilterExpression` (mini-linguagem) podem, cada um isoladamente, caber dentro de todos os limites e a combinação dos dois estourar um teto — por exemplo, dois grupos de 55 condições cada um ficam abaixo do `MaxNodes` default (100), mas a árvore combinada (`FilterGroup(And, [Filter, filtro-da-expressão])`) soma 113 nós. Por isso `RequestQueryExtensions.ToQuerySpec<T>()` (e, do mesmo jeito, `QuerySpecModelBinder<T>.BuildSpec`) revalida a árvore final já combinada, inteira, depois de montá-la — não basta cada origem passar isoladamente.

### O erro

Um limite violado lança `FilterLimitExceededException` (`Queryable.DynamicFilter.Filtering`), especialização de `ArgumentException`. Expõe `Limit` (`FilterLimitKind`: `MaxDepth`, `MaxNodes`, `MaxExpressionLength`, `MaxInItems`, `MaxPageSize`, `MaxSortFields` ou `MaxQuantifierDepth`), `Found` (o valor efetivamente encontrado) e `Allowed` (o teto configurado), além da mensagem já com os números embutidos.

### Resposta HTTP: 400 em vez de 500

`QuerySpecModelBinder<T>.BindModelAsync` (o binder usado por `[FromQuery] QuerySpec<T>`, Caminho A) captura `FilterExpressionSyntaxException` e `FilterLimitExceededException` e as converte em `ModelState`/`ModelBindingResult.Failed()` — com `[ApiController]`, isso vira automaticamente um `400` com a mensagem do erro, em vez do `500` não tratado que a exceção produziria antes. Essa é uma mudança de comportamento em relação às versões anteriores, onde erro de sintaxe da mini-linguagem e (agora) erro de limite escapavam como exceção não capturada.

Essa conversão para 400 é específica do binder — o método estático `QuerySpecModelBinder<T>.BuildSpec` continua **lançando** as duas exceções (é assim que fica testável sem infraestrutura web), e `RequestQueryExtensions.ToQuerySpec<T>()` (Caminho B, chamado manualmente dentro da ação do controller) também lança normalmente. Se você chama `ToQuerySpec<T>()` você mesmo dentro de uma ação, sem um middleware de exceção global, o mesmo erro ainda vira 500.

## Códigos de erro

Todo erro de entrada do cliente é `QueryableException` (namespace `Queryable.DynamicFilter`, deriva de `ArgumentException`), com um **código estável** em `ErrorCode` e o campo envolvido em `Field`. A mensagem está em português e pode mudar; o código não. O jeito mais curto de responder `400` com `ProblemDetails`:

```csharp
builder.Services.AddQueryableProblemDetails();
// ...
app.UseExceptionHandler();
```

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Consulta inválida",
  "status": 400,
  "detail": "Valor 'abc' inválido para o campo 'preco' (tipo esperado: Decimal).",
  "errorCode": "invalid_value",
  "field": "preco"
}
```

`QueryableExceptionHandler` (o `IExceptionHandler` registrado) também desembrulha a `BadHttpRequestException` do binding do Minimal API. Exceções que não vieram da biblioteca passam adiante, para os seus handlers. Se preferir montar a resposta você mesmo, trate `QueryableException` no seu handler.

| Código (`QueryableErrorCodes`) | Quando |
| --- | --- |
| `field_not_filterable` | Filtro por campo inexistente ou não exposto |
| `field_not_sortable` | `sort` por campo inexistente ou não exposto |
| `collection_not_scalar` | Coleção usada como valor escalar em filtro ou ordenação |
| `invalid_value` | Valor que não converte para o tipo do campo; cursor inválido |
| `invalid_query_filter` | `RequestQuery.QueryFilter` malformado |
| `filter_syntax` | Erro de sintaxe na mini-linguagem (`FilterExpressionSyntaxException`) |
| `limit_exceeded` | Limite de `FilterLimits` excedido (`FilterLimitExceededException`) |
| `page_out_of_range` | `page` grande a ponto de estourar o deslocamento |
| `operator_not_supported` | Operador que não se aplica ao tipo do campo (`contains` num número, `isnull` num campo não anulável) |

`FilterExpressionSyntaxException` e `FilterLimitExceededException` são especializações de `QueryableException`. As extensões `GetQueryableErrorCode()`/`GetQueryableField()` continuam existindo para código escrito na 10.x.

### Limites configurados no corpo JSON

Desde a 11.0, `AddQueryableDynamicFilter` aplica os `FilterLimits` configurados ao conversor de `FilterNode` nas `JsonOptions` do MVC e do Minimal API, sem registro manual. Um `[FromBody] QuerySpec<T>` ou `[FromBody] RequestQuery` é validado com os mesmos limites da query string, nas duas direções (mais restritivos ou mais permissivos que os defaults).

Se você desserializa com `JsonSerializerOptions` próprias, registre o conversor nelas com `options.AddQueryableFilterLimits(limits)` (`Queryable.DynamicFilter.Extensions`). Sem isso, o atributo do tipo valida pelos defaults (`FilterLimits.Default`).

Quem consome o `FilterLimits` do container: o model binder (via `HttpContext.RequestServices`), `QuerySpec<T>.BindAsync`, as `JsonOptions` e `PagedQueryService`. Se você chama `RequestQueryExtensions.ToQuerySpec<T>()` manualmente, passe o `FilterLimits` resolvido do DI; sem o argumento, o método usa `FilterLimits.Default`.

**A ordem de registro não importa mais.** Os limites usam o Options pattern: `AddQueryableDynamicFilter(limits => ...)`, `AddQueryableDynamicFilterEfCore(limits => ...)` e `Configure<FilterLimits>(...)` se acumulam em qualquer ordem (na 10.x, configurar depois de `AddQueryableDynamicFilterEfCore()` era ignorado).

## Limitações e armadilhas conhecidas

- **Navegação bidirecional é segura; coleções não são navegáveis; há teto de profundidade.** `PathExtension.BuildPropertyPaths<T>` tem três guardas contra o mapeamento explodir: (1) **guarda de coleção** — uma propriedade cujo tipo implementa `IEnumerable` (e não é `string`) continua entrando no mapa de aliases, mas a recursão não desce dentro dela; isso elimina o vetor clássico de recursão infinita em navegação bidirecional de EF Core (`Produto.Categoria` / `Categoria.Produtos`) e também os aliases lixo que antes vinham de `List<T>` (`.capacity`, `.count`, `.item`); (2) **guarda de ciclo por caminho** — um tipo já presente no caminho atual não é reentrado, mas isso vale só por caminho, não globalmente, de propósito: ramos irmãos do mesmo tipo (ex.: `Pedido.EnderecoEntrega` e `Pedido.EnderecoCobranca`, ambos `Endereco`) continuam os dois mapeados; (3) **limite de profundidade** — `MaxDepth = 5` níveis de aninhamento, além disso o mapeamento simplesmente para de descer. Na prática, isso significa que `Produto.Categoria` e `Categoria.Produtos` coexistindo não quebra mais nada, mas também que não dá para filtrar *através* de uma coleção (`categoria.produtos.nome` não é endereçável — só o que estiver até 5 níveis de navegação simples de profundidade). Usar a própria propriedade de coleção diretamente em filtro ou ordenação (`?produtos=x`, `?sort=produtos`) lança `ArgumentException` com mensagem dedicada que aponta o caminho de saída — mapear `.Count` via configuração fluent (ver [Filtrar ou ordenar pela quantidade de itens de uma coleção](#filtrar-ou-ordenar-pela-quantidade-de-itens-de-uma-coleção)); antes disso era `InvalidCastException` (ou outro erro obscuro) em vez de um erro claro.
- **O operador `in` usa a mesma conversão de valor dos demais operadores.** `BuildInExpression` (em `Builders/FilterBuilder.cs`) compartilha o conversor escalar usado por `ConvertValue`, então `Guid`, enum, `DateOnly`, `TimeOnly`, `Nullable<T>` e o literal `"null"` funcionam normalmente dentro de `in` — por exemplo `id__in=3fa85f64-5717-4562-b3fc-2c963f66afa6,7c9e6679-7425-40de-944b-e07fc1f90ae7` funciona. Duas coisas a saber: uma lista `in` sem nenhum item válido após o split lança `ArgumentException`; e itens vazios ou só com espaço em branco na lista são ignorados silenciosamente (`id__in=1,,2` equivale a `id__in=1,2`).
- **`contains`, `startswith`, `endswith` e as variantes `i*` só são suportados em `string`.** Usá-los em outro tipo lança `QueryableException` com código `operator_not_supported` (na 10.x era `NotSupportedException`). `isnull` só é aceito em campo anulável e com valor `true`/`false`.
- **Trimming e Native AOT não são suportados.** A biblioteca resolve propriedades por reflexão sobre `T` e monta tipos genéricos em tempo de execução (`MakeGenericType`), o que o trimmer não consegue analisar. Num app publicado com `PublishTrimmed`/`PublishAot`, propriedades usadas só via filtro podem ser removidas. O pacote não se declara `IsTrimmable`; se você precisa de trimming, preserve os tipos consultáveis (`DynamicDependency` ou um arquivo de descritores do trimmer).
- **`Page` e `PageSize` ignoram valores `<= 0` silenciosamente**, mantendo o valor anterior (`Page` default `1`, `PageSize` default `10`) em vez de lançar erro — vale em `QuerySpec<T>` e, por consequência, em `RequestQuery.ToQuerySpec<T>()`. É decisão de design (clamp de paginação): `?page=0` e `?page=-5` devolvem a página 1 com 200, sem sinal de que o parâmetro foi ignorado; se a sua API precisa de 400 nesse caso, valide `Page`/`PageSize` antes de chamar a biblioteca. O teto superior de `PageSize`, por outro lado, **é** erro: `FilterLimits.MaxPageSize` (default 1000) — ver [Limites de segurança](#limites-de-segurança-de-filtros-compostos).
- **Sem `sort` explícito e sem `DefaultSort(...)` configurado, `SortBuilder` aplica `OrderBy(x => 0)`.** Isso garante que `Skip`/`Take` sejam avaliados de forma determinística pelo provider LINQ, mas não implica ordem estável entre páginas no banco — se os dados mudam entre duas requisições paginadas sem ordenação real, o mesmo item pode aparecer em páginas diferentes ou ser pulado.
- **Esse mesmo `OrderBy(x => 0)` descarta qualquer ordenação aplicada à `query` antes de `ApplyFilterPaginatedAsync`, e um `OrderBy` incondicional em `afterSpec` sobrescreve o `sort` do cliente pelo mesmo motivo** — ver [Armadilha: ordenação em `ApplyFilterPaginatedAsync`](#armadilha-ordenação-em-applyfilterpaginatedasync) para o padrão correto (ordenação padrão condicional dentro do `afterSpec`).
- **Chave de filtro ou campo de ordenação desconhecido (ou não exposto) lança `QueryableException`** (`"Campo 'X' não é pesquisável."` para filtro; mensagem equivalente para ordenação). Sem `AddQueryableProblemDetails()` ou outro tratamento de exceção, isso retorna 500 ao cliente em vez de 400. O mesmo tratamento cobre usar uma coleção exposta diretamente em filtro ou ordenação: também lança `QueryableException` (mensagem própria, apontando para `.Count` via configuração fluent), então um único `catch` na borda HTTP resolve os dois casos. Um alias declarado só para o outro uso (`FilterOnly()` usado em `sort=`, ou `SortOnly()`/`ForSort(...)` usado em filtro) recebe a **mesma mensagem** de campo inexistente/não pesquisável — de propósito, para não revelar pela mensagem de erro que o campo existe e só está restrito ao outro lado.
- **Valor que não converte para o tipo do campo também lança `QueryableException`** (desde a 10.13.0, como `ArgumentException`; desde a 11.0, `QueryableException`): `?preco=abc`, `?id=nao-e-guid` ou um número que estoura o tipo dão `"Valor 'abc' inválido para o campo 'preco' (tipo esperado: Decimal)."`, com a exceção original em `InnerException`. Antes escapavam `FormatException`/`InvalidCastException`/`OverflowException`, que um `catch (ArgumentException)` não pegava. `"null"` num campo não anulável também é `ArgumentException`.
- **Tipos suportados na conversão de valores:** todos os primitivos, `string`, `decimal`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid`, `char`, enums e os respectivos `Nullable<T>`, sempre com cultura invariante (`.` decimal, datas ISO 8601).
- **Os valores de filtro vão para o SQL como parâmetros** (desde a 10.13.0), não como literais: `?nome=ana` e `?nome=bia` geram o mesmo SQL com `@p` diferente, então o EF Core reaproveita a consulta compilada e o banco reaproveita o plano. A lista do `in` também vai como um único parâmetro.
- **Chave de filtro repetida na query string:** vale a última ocorrência (`?nome=a&nome=b` filtra por `b`), exceto no operador `in`, em que as ocorrências se somam (`?id__in=1&id__in=2` equivale a `?id__in=1,2`).
- **Indexers e propriedades sem getter público não são endereçáveis** e não entram no mapa de aliases.
- **`?page=` muito grande** (a ponto de `(page - 1) * pageSize` estourar `int`) lança `QueryableException` (`page_out_of_range`) em vez de chegar ao provider como `Skip` negativo.
- **`QueryFilter` malformado também lança `QueryableException`** (`invalid_query_filter`) — um item sem `=` (ex.: `"ativo"`) ou com chave vazia (ex.: `"=true"`) invalida a requisição inteira.

## Testes

O repositório tem três suítes: `tests/Queryable.Tests` (núcleo), `tests/Queryable.EntityFrameworkCore.Tests` (integração EF Core, contra SQLite in-memory — necessário para pegar erro de tradução para SQL que uma lista em memória não revelaria) e `tests/Queryable.Sample.Tests` (requisições HTTP de ponta a ponta contra a API de exemplo em `samples/Queryable.Sample.Api`, com controller e Minimal API). Roda com:

```bash
dotnet test
```

Benchmarks (BenchmarkDotNet) ficam em `benchmarks/Queryable.Benchmarks`:

```bash
dotnet run -c Release --project benchmarks/Queryable.Benchmarks -- --filter '*'
```

## Licença

MIT License © 2025 Samuel G. F. Dias
