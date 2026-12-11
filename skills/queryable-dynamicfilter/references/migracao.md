# Migração entre versões do Queryable.DynamicFilter

Mudanças de `10.1.0` até `11.0.0`, levantadas do código e das tags do repositório
(<https://github.com/SamuelGFDias/Queryable/tags>). `Queryable.DynamicFilter` e
`Queryable.DynamicFilter.EntityFrameworkCore` saem sempre juntos, com a mesma versão: atualize os
dois para o mesmo número.

Nenhuma versão 10.x remove membro público nem quebra compilação de código que usava a API
documentada. A **11.0.0** é a exceção: é uma major com quebras de compilação e de comportamento,
descritas na última seção. O que muda é **comportamento**, em geral do lado de quem chama a API HTTP. Por isso,
para cada versão entre a de origem (exclusive) e a de destino (inclusive):

1. leia a seção;
2. rode as buscas sugeridas no projeto;
3. anote o que afeta o **contrato HTTP** para avisar a pessoa (frontend, integrações, Swagger
   salvo precisam saber).

Legenda: **[HTTP]** muda o que o cliente da API observa; **[código]** exige ou recomenda mudança
no código do projeto; **[aditivo]** recurso novo, opcional.

## Resumo rápido

| Versão | O que muda | Impacto |
| --- | --- | --- |
| 10.2.0 | Conversão de valores culture-invariant; guardas contra recursão; `in` mais estrito; README no pacote | **[HTTP]** decimais/datas, aliases de coleção somem |
| 10.3.0 | Mapa de caminhos com cache (`IPropertyPathProvider` singleton) | [aditivo] |
| 10.4.0 | Árvore de filtro composto (`FilterNode`) no motor | [aditivo] |
| 10.5.0 | Configuração fluente (`QueryableConfiguration<T>`) | [aditivo], recomenda revisar superfície |
| 10.6.0 | `Filter` (árvore JSON) em `QuerySpec<T>` e `RequestQuery` | [aditivo], cuidado com campo `filter` no corpo |
| 10.7.0 | Mini-linguagem `filter=` na query string; `RequestQuery.FilterExpression` | **[HTTP]** chave `filter` reservada |
| 10.8.0 | `FilterLimits` (profundidade, nós, tamanho, itens de `in`); 400 no binder | **[HTTP]** filtros compostos grandes rejeitados |
| 10.8.1 | `PagedQueryService` passa a respeitar limites do DI | **[HTTP]** se limites customizados |
| 10.9.0 | `MaxPageSize` (1000); limites configurados no conversor JSON | **[HTTP]** `pageSize > 1000` rejeitado |
| 10.10.0 | `FilterGroup` com igualdade por valor | [código] raro |
| 10.11.0 | Coleção em filtro/ordenação dá `ArgumentException` clara; `.Count` via fluente | [código] tratamento de erro |
| 10.12.0 | `FilterOnly()`/`SortOnly()`/`ForSort()`; enum numérico fora do enum rejeitado | **[HTTP]** enum inválido vira erro |
| 10.13.0 | Valores como parâmetro SQL; erro de conversão vira `ArgumentException`; `HasNext` com `SkipTotalCount`; `MaxSortFields`; `QuerySpec<T>` no `IPagedQueryService`; 7 operadores novos; `any`/`all`; `DefaultSort`; Minimal API; código de erro; paginação por cursor | **[HTTP]** valor inválido vira 400, `sort` com mais de 10 campos rejeitado, chaves `after` e operadores novos reservados |
| 11.0.0 | Namespace `Queryable.DynamicFilter`; só escalares da raiz expostos por padrão; `QueryableException`; `PagedResult` imutável e `TotalCount` long; ASP.NET Core integrado | **[código]** quebra compilação; **[HTTP]** navegações deixam de ser filtráveis sem `For` |

---

## 10.1.0 → 10.2.0

**Conversão de valores passou a usar `CultureInfo.InvariantCulture`** **[HTTP]**
Antes, `Convert.ChangeType`, `DateOnly.Parse` e `TimeOnly.Parse` usavam a cultura do servidor.
Num servidor pt-BR, `preco__gte=10.50` virava `1050` e `10,50` virava `10.5`. Agora vale sempre o
formato invariante: `.` é separador decimal e `,` é separador de milhar (`10,50` vira `1050`, sem
erro). Datas são lidas no formato invariante (`01/02/2025` é 2 de janeiro); use ISO
`yyyy-MM-dd`.

- Procure no frontend/integrações quem monta filtros numéricos com vírgula decimal ou datas em
  `dd/MM/yyyy`, e passe para `10.50` e `2025-02-01`.
- Servidores em cultura `en-US`/invariante não percebem diferença.

**Guardas na varredura de propriedades** **[HTTP]**
A varredura por reflexão não desce mais dentro de coleções, não reentra um tipo que já está no
caminho atual (navegação bidirecional) e para em 5 níveis. Consequências:

- Somem aliases que vinham de dentro de `List<T>`/coleções: `produtos.count`, `produtos.capacity`,
  `produtos.item...` e qualquer `x.colecao.campo`. A própria propriedade de coleção continua no
  mapa (e, a partir de 10.11.0, gera erro claro se usada). Para filtrar por quantidade, use
  `For(c => c.Produtos.Count).As("...")` (10.11.0+).
- Somem os aliases com mais de 5 níveis de navegação.
- Projetos com navegação bidirecional ou autorreferência que antes estouravam
  `StackOverflowException` passam a funcionar. Numa autorreferência (`Funcionario.Gestor` do tipo
  `Funcionario`), `gestor` entra no mapa mas `gestor.nome` não, porque o tipo já está no caminho.
  Para expor esse campo, use configuração fluente (10.5.0+): `For(f => f.Gestor.Nome).As("gestorNome")`.
- Busque no frontend chaves de filtro/`sort` com três ou mais pontos ou passando por coleção.

**Operador `in` usa a mesma conversão dos demais** **[HTTP]**
`Guid`, enum, `DateOnly`, `TimeOnly`, `Nullable<T>` e `null` passam a funcionar dentro de `in`.
Itens vazios são ignorados (`id__in=1,,2` = `id__in=1,2`) e uma lista sem nenhum item válido
(`id__in=,`) agora lança `ArgumentException` em vez de gerar filtro que não casa com nada.

**README empacotado nos dois pacotes** — só documentação.

## 10.2.0 → 10.3.0

**`IPropertyPathProvider` com cache** [aditivo]
`AddQueryableDynamicFilter()` passa a registrar `IPropertyPathProvider`
(`ReflectionPropertyPathProvider`) como **singleton**; `FilterBuilder` e `SortBuilder` recebem o
provider por construtor. O construtor sem parâmetros continua existindo.

- Se o projeto registrava `IFilterBuilder`/`ISortBuilder` à mão com `new FilterBuilder()`, prefira
  resolver pelo DI (a partir de 10.5.0 isso passa a ser necessário para a configuração fluente
  valer).
- Quem implementa `IPropertyPathProvider` próprio pode registrá-lo antes de
  `AddQueryableDynamicFilter()`, que usa `TryAdd`.

## 10.3.0 → 10.4.0

**Árvore `FilterNode`** [aditivo]
`FilterCondition`, `FilterGroup`, `FilterNot` (namespace `Queryable.Filtering`). O dicionário de
filtros passa a ser compilado pela árvore internamente, com resultado idêntico.
`IFilterBuilder` ganhou `BuildPredicate<T>(FilterNode)` como método padrão de interface:
implementações próprias de `IFilterBuilder` continuam compilando, mas lançam
`NotSupportedException` se receberem uma árvore. Se o projeto tem `IFilterBuilder` próprio e vai
usar filtros compostos, implemente a sobrecarga ou herde o comportamento de `FilterBuilder`.

## 10.4.0 → 10.5.0

**Configuração fluente** [aditivo]
`QueryableConfiguration<TEntity>` com `For(...).As(...)`, `Ignore(...)`, `OnlyMapped()`;
registro por `AddQueryableConfiguration<T>()` ou `AddQueryableConfigurationsFromAssembly(...)`.
Tudo continua igual sem configuração.

- Boa hora para **revisar a superfície exposta**: toda propriedade pública continua filtrável por
  padrão. Pergunte à pessoa se alguma entidade exposta tem campo sensível e proponha
  `OnlyMapped()` ou `Ignore(...)`. Restringir é mudança **[HTTP]**: combine com quem consome.
- `[Queryable("alias")]` continua funcionando; pode ser migrado para `For(...).As("alias")` se o
  domínio não deve referenciar o pacote.
- Ao **renomear** um alias, o alias automático antigo continua resolvendo em paralelo. Mantenha os
  dois por um período de transição e só depois remova o antigo com `Ignore(...)`.
- `new FilterBuilder()`/`new SortBuilder()` sem argumentos ignoram a configuração fluente.

## 10.5.0 → 10.6.0

**`Filter` (árvore JSON) em `QuerySpec<T>` e `RequestQuery`** [aditivo]
Corpo JSON com `{ "logic": "or", "children": [...] }`, `{ "field", "operator", "value" }` ou
`{ "not": ... }`. Combina por `AND` com os filtros do dicionário.

- Se o projeto tem classe própria que **herda** de `RequestQuery`/`QuerySpec<T>` e já declarava
  uma propriedade `Filter`, há conflito de nome; renomeie a do projeto.
- Corpos JSON que já mandavam um campo `filter` com outro formato agora são interpretados como
  `FilterNode` e podem falhar na desserialização.

## 10.6.0 → 10.7.0

**Mini-linguagem `filter=` na query string** **[HTTP]**
`?filter=(nome__contains=ana or nome__contains=joao) and ativo=true`; em `RequestQuery`, a
propriedade `FilterExpression`. Erro de sintaxe lança `FilterExpressionSyntaxException`.

- **A chave `filter` passou a ser reservada** no binder de `QuerySpec<T>`. Se alguma entidade tem
  propriedade chamada `Filter` e o cliente filtrava com `?filter=valor`, isso agora é lido como
  expressão e quase sempre dá erro de sintaxe. Exponha a propriedade com outro alias
  (`For(x => x.Filter).As("filtro")` ou `[Queryable("filtro")]`) e avise os clientes.
- A lógica do binder foi extraída para `QuerySpecModelBinder<T>.BuildSpec(query, limits)`, útil
  para Minimal API.
- `FilterOperators.All` passa a ser a lista oficial de operadores.

## 10.7.0 → 10.8.0

**Limites de segurança (`FilterLimits`)** **[HTTP]**
Filtros compostos (JSON ou `filter=`) passam a ter tetos: `MaxDepth = 6`, `MaxNodes = 100`,
`MaxExpressionLength = 4096`, `MaxInItems = 200`. Acima disso, `FilterLimitExceededException`.

- Se algum cliente monta filtros compostos grandes (lista `in` com centenas de ids, por exemplo),
  configure `AddQueryableDynamicFilter(limits => ...)` com tetos adequados. Os limites valem só
  para a árvore composta; filtros simples `campo__in=...` da query string não são contados em
  `MaxInItems`.
- No Caminho A (`[FromQuery] QuerySpec<T>`), erro de sintaxe e de limite passam a virar `400`
  pelo binder, em vez de `500`. Se o projeto tinha tratamento próprio para isso, pode simplificar.
- `RequestQueryExtensions.ToQuerySpec<T>(request, limits)` ganhou parâmetro opcional `limits`.
  Código que chama `ToQuerySpec` à mão deve passar o `FilterLimits` resolvido do DI. (O parâmetro
  novo é compatível em código-fonte; uma biblioteca intermediária compilada contra a versão
  anterior precisa ser recompilada.)

## 10.8.0 → 10.8.1

**`PagedQueryService` respeita os limites do DI** **[HTTP]**
Antes, `IPagedQueryService` validava sempre contra os defaults e ignorava
`AddQueryableDynamicFilter(Action<FilterLimits>)`. Agora usa os limites registrados.

- Projeto com limites **mais restritivos** passa a rejeitar requisições que antes passavam.
- Confira a ordem no `Program.cs`: `AddQueryableDynamicFilter(limits => ...)` tem que vir
  **antes** de `AddQueryableDynamicFilterEfCore()`. Na ordem inversa, os limites customizados
  continuam ignorados, agora sem nem o bug para explicar.

## 10.8.1 → 10.9.0

**`MaxPageSize` (default 1000)** **[HTTP]**
`pageSize` acima de `FilterLimits.MaxPageSize` lança `FilterLimitExceededException`
(`FilterLimitKind.MaxPageSize`), verificado no binder (vira `400`) e em `ToQuerySpec`/`PagedQueryService`.

- Busque clientes que pedem `pageSize` alto para "trazer tudo" (exportações, combos). Ou eles
  passam a paginar, ou o projeto sobe `MaxPageSize`.
- `Page`/`PageSize` `<= 0` continuam sendo ignorados em silêncio (viram 1 e 10). Isso é decisão
  de design, não bug.
- `QuerySpec<T>` montado à mão e aplicado direto por `IQuerySpecApplier` não passa por essa checagem.

**Limites configurados no conversor JSON** [aditivo]
`JsonSerializerOptions.AddQueryableFilterLimits(limits)`. Se o projeto configurou limites
**maiores** que os defaults e recebe filtro composto em corpo JSON, registre o conversor nas
`JsonOptions` (snippet em `setup.md`), senão o corpo continua barrado pelos defaults.

## 10.9.0 → 10.10.0

**`FilterGroup` compara por valor** [código]
Duas árvores com o mesmo conteúdo agora são `==` e têm o mesmo `GetHashCode()`, inclusive os
filhos de `FilterGroup`. Só afeta código que usava `FilterGroup` como chave de dicionário/cache ou
comparava árvores esperando igualdade por referência.

## 10.10.0 → 10.11.0

**Coleção em filtro ou ordenação dá erro claro** [código]
`?produtos=x` ou `?sort=produtos` lança `ArgumentException` com mensagem que aponta o caminho
(`.Count` via configuração fluente), em vez de `InvalidCastException` ou outro erro obscuro.

- Se o projeto tratava `InvalidCastException` para esse caso, troque por `ArgumentException`.
- Novo: `For(c => c.Produtos.Count).As("qtd_produtos")` permite filtrar e ordenar pela quantidade
  de itens (vira subconsulta `COUNT` no EF Core). `Any`/`all` sobre itens ainda não existe.

## 10.11.0 → 10.12.0

**Enum numérico fora do enum é rejeitado** **[HTTP]**
`situacao=999` (valor não definido no enum) antes rodava e devolvia lista vazia com `200`; agora
lança `ArgumentException`, igual a um nome inválido. Para enums `[Flags]`, combinações válidas
de bits continuam aceitas. Vale também dentro de `in`.

- Verifique se algum cliente manda valores numéricos de enum que não existem mais no código.

**Filtro e ordenação separados por alias** [aditivo]
`For(...).FilterOnly()`, `For(...).SortOnly()` e `ForSort(p => expressão).As("alias")`
(ordenação por expressão, nunca filtrável; `As(...)` obrigatório, senão
`InvalidOperationException` ao registrar).

- `For(...)` sem qualificador continua valendo para os dois usos: nada muda sem configuração nova.
- Um alias usado no lado errado (`FilterOnly` em `sort=`) recebe a mesma mensagem de campo
  inexistente.
- Quem implementa `IPropertyPathProvider` próprio: ganhou `GetPaths<T>(QueryableUsage)` e
  `GetSortExpressions<T>()` com implementação padrão; continua compilando, só não vai suportar
  `FilterOnly`/`SortOnly`/`ForSort` até sobrescrever.
- Quem chama `IPropertyPathProvider.GetPaths<T>()` direto: com configuração `FilterOnly`/`SortOnly`,
  esse mapa só contém o que vale nos dois usos.
- Útil para ordenação padrão composta: declare `ForSort(...).As("nomeExibicao")` e use
  `Sort = "nomeExibicao"` como default do `RequestQuery`.

## 10.12.0 → 10.13.0

**Valor que não converte vira `ArgumentException`** **[HTTP]**
`?preco=abc`, `?id=nao-e-guid`, número que estoura o tipo e `"null"` em campo não anulável antes
escapavam como `FormatException`/`InvalidCastException`/`OverflowException` (500 mesmo com um
`catch (ArgumentException)` na borda). Agora são `ArgumentException` com campo, valor e tipo
esperado na mensagem.

- Busque `catch (FormatException` / `catch (InvalidCastException` em volta da biblioteca: viraram
  código morto; o `catch (ArgumentException)` cobre tudo.

**Novos tipos convertidos** [aditivo] — `DateTimeOffset`, `TimeSpan` (antes davam erro) e `char`.

**Valores de filtro como parâmetros SQL** [aditivo, sem mudança de resultado]
O SQL gerado muda (`@p` no lugar do literal), o resultado não. Quem compara SQL gerado em teste
(`ToQueryString()`) precisa atualizar a asserção.

**`HasNext` correto com `SkipTotalCount`** **[HTTP]**
Antes `HasNext` era sempre `false` quando a contagem era omitida. Agora o serviço busca
`PageSize + 1` itens e informa se há próxima página. `TotalCount` e `TotalPages` continuam `0`.

**`FilterLimits.MaxSortFields` (default 10)** **[HTTP]**
`sort` com mais de 10 campos passa a ser rejeitado com `FilterLimitExceededException`
(`FilterLimitKind.MaxSortFields`). Aumente o limite se algum cliente legítimo ordena por mais.

**Chave repetida na query string** **[HTTP]**
`?nome=a&nome=b` antes virava o valor literal `"a,b"`; agora vale a última ocorrência. Para `in`,
as ocorrências se somam (`?id__in=1&id__in=2` = `?id__in=1,2`), como antes.

**`?page=` gigante** **[HTTP]** — overflow de `(page - 1) * pageSize` vira `ArgumentException`.

**`IPagedQueryService` aceita `QuerySpec<TEntity>`** [aditivo]
Novas sobrecargas de `ApplyFilterPaginatedAsync`. Quem implementa `IPagedQueryService` próprio
continua compilando (implementação padrão lança `NotSupportedException`).

**`AddQueryableDynamicFilterEfCore(Action<FilterLimits>)`** [aditivo]
Substitui a combinação `AddQueryableDynamicFilter(limits => ...)` + `AddQueryableDynamicFilterEfCore()`
e elimina a armadilha de ordem.

**Pacote** [aditivo] — o `.nupkg` passa a trazer o XML de documentação (IntelliSense) e não pede
mais aceite de licença na instalação.

**Operadores novos** **[HTTP]** [aditivo]
`startswith`, `endswith`, `icontains`, `istartswith`, `iendswith`, `nin` e `isnull`. Um campo cujo
nome real termine em `__startswith`, `__nin` etc. passaria a ser lido como operador — improvável,
mas busque no Swagger/contrato por chaves com `__`.

**`any` / `all` sobre coleções** [aditivo]
`filter=produtos any (ativo=true)` e o nó JSON `{ "collection": "produtos", "any": {...} }`. Avise
quem consome: `all` em coleção vazia é verdadeiro. Novo limite `FilterLimits.MaxQuantifierDepth`
(default 2).

**`DefaultSort(...)` na configuração fluente** [aditivo] **[código, recomendado]**
Substitui a ordenação padrão condicional dentro do `afterSpec`. Busque
`string.IsNullOrWhiteSpace(request.Sort)` / `IsNullOrWhiteSpace(spec.Sort)` em volta de
`ApplyFilterPaginatedAsync` e troque por `DefaultSort(...)` na `QueryableConfiguration<T>` do tipo.
Sem `DefaultSort`, nada muda (`OrderBy(x => 0)` como antes).

**Minimal API** [aditivo] — `QuerySpec<T>` tem `BindAsync`; um parâmetro `QuerySpec<T>` num
`MapGet` é montado da query string sem registro. Erro de sintaxe/limite vira 400 e a mensagem fica
em `HttpContext.Items[QuerySpec<T>.BindErrorKey]`.

**Código de erro estável** [aditivo] **[código, recomendado]**
`ex.GetQueryableErrorCode()` / `ex.GetQueryableField()` (namespace `Queryable`) em qualquer
`ArgumentException` da biblioteca. Troque tratamento por texto de mensagem por código. Os tipos das
exceções não mudaram (continuam `ArgumentException` exata, exceto `FilterExpressionSyntaxException`
e `FilterLimitExceededException`, que agora derivam de `QueryableException`, ainda
`ArgumentException`).

**Paginação por cursor** **[HTTP]** [aditivo]
`IPagedQueryService.ApplyFilterKeysetAsync` e `QuerySpec<T>.After`/`RequestQuery.After`. A chave
`after` da query string passa a ser reservada: um campo chamado `after` deixa de ser filtrável pela
forma `?after=...` (use `?after__eq=...`). Quem implementa `IPagedQueryService` ou `ISortBuilder`
próprios continua compilando (implementação padrão lança `NotSupportedException`).
`new PagedQueryService(applier, null)` com `null` literal fica ambíguo: passe
`(FilterLimits?)null` ou omita o argumento.

**Trimming/AOT** — continua não suportado; agora documentado no README.

---

## 10.13.0 → 11.0.0

Major com quebras. Faça na ordem: compilar, depois revisar o que muda para o cliente HTTP.

**Namespace e assembly renomeados** **[código]**
O namespace raiz passou de `Queryable` para `Queryable.DynamicFilter`, e os assemblies agora se
chamam como os pacotes (`Queryable.DynamicFilter.dll`, `Queryable.DynamicFilter.EntityFrameworkCore.dll`).
Os IDs dos pacotes não mudaram.

- Troque `using Queryable.Core;` por `using Queryable.DynamicFilter.Core;` (o mesmo para
  `Builders`, `Configuration`, `Extensions`, `Filtering`, `Interfaces`, `Attributes` e
  `EntityFrameworkCore.*`) e `using Queryable;` por `using Queryable.DynamicFilter;`.
  Busca: `grep -rn "using Queryable\b\|using Queryable\." --include=*.cs`.

**Só os escalares da raiz são expostos por padrão** **[HTTP]** **[código]**
Sem configuração, só propriedades escalares declaradas no próprio tipo (números, texto, datas,
`bool`, `Guid`, enums e anuláveis) são filtráveis/ordenáveis. Navegações (`categoria.nome`) e
coleções (`produtos`, inclusive em `any`/`all`) passam a dar `field_not_filterable` /
`field_not_sortable`.

- Levante quais chaves com ponto o frontend usa (`grep` por `\.\w+__` ou `\.\w+=` nas chamadas,
  Swagger, coleções do Postman) e quais filtros usam `any`/`all`.
- Para cada navegação usada, exponha o caminho: `For(p => p.Categoria.Nome)` (mantém o alias
  `categoria.nome`) ou `For(p => p.Categoria.Nome).As("categoria")`. Para coleções em `any`/`all`:
  `For(c => c.Produtos)`.
- Para manter o comportamento antigo de uma vez: `ExposeAll()` na configuração do tipo, ou
  `services.AddQueryableDefaultExposure(QueryableExposure.All)` na aplicação inteira. É o caminho
  mais rápido para migrar, mas devolve a superfície de exposição da 10.x; prefira `For(...)`.

**Todo erro de entrada é `QueryableException`** **[código]**
Campo, valor, `QueryFilter`, página, cursor e operador incompatível agora lançam
`QueryableException` (deriva de `ArgumentException`, então `catch (ArgumentException)` continua
pegando). Mudam:
- comparação de tipo exata (`ex.GetType() == typeof(ArgumentException)`,
  `Assert.Throws<ArgumentException>` em testes) — troque por `QueryableException`;
- operador de texto em campo não texto (`contains` num número) e `isnull` em campo não anulável
  eram `NotSupportedException`; agora são `QueryableException` com código
  `operator_not_supported`. Busque `catch (NotSupportedException`.

**Erros como 400 sem código próprio** [aditivo, recomendado]
`services.AddQueryableProblemDetails()` + `app.UseExceptionHandler()` responde `400` com
`ProblemDetails`, `errorCode` e `field`. Substitui o handler manual da 10.13.0 (busque
`GetQueryableErrorCode` no `Program.cs`).

**Minimal API: `BindAsync` lança `BadHttpRequestException`** **[código]**
Erro de sintaxe/limite no binding não devolve mais `null` nem preenche
`HttpContext.Items["Queryable.BindError"]` (a constante `QuerySpec<T>.BindErrorKey` foi removida).
Lança `BadHttpRequestException` (400) com a `QueryableException` em `InnerException`; o
`AddQueryableProblemDetails()` já trata. Busque `BindErrorKey`.

**`PagedResult<T>` e `PageMeta` imutáveis; `TotalCount` long** **[código]**
Viraram `record` com `init`. `Items` é `IReadOnlyList<T>` e `TotalCount`/`TotalPages` são `long`.
O JSON não muda. Busque:
- `.Items.Add(` / `.Items =` / `.Meta.` com atribuição — use `with` ou monte de novo;
- `int total = result.Meta.TotalCount` — passe para `long`;
- `ToPagedResult(` com `List<T>` funciona (aceita `IReadOnlyList<T>`), mas o total agora é `long`.

**Limites: Options pattern e JSON automático** [aditivo] **[código, recomendado]**
`FilterLimits` passa a ser configurado como opções (`Configure<FilterLimits>(...)`, inclusive de
`IConfiguration`), em qualquer ordem: a armadilha de chamar `AddQueryableDynamicFilter(limits => ...)`
depois de `AddQueryableDynamicFilterEfCore()` acabou. Os limites chegam sozinhos às `JsonOptions` do
MVC e do Minimal API: remova os blocos `AddOptions<JsonOptions>().Configure<FilterLimits>(... AddQueryableFilterLimits ...)`
(continuam funcionando, só ficaram redundantes).

**Dependência de ASP.NET Core** **[código]**
O núcleo passou a referenciar o framework `Microsoft.AspNetCore.App` no lugar do pacote
`Microsoft.AspNetCore.Mvc.Abstractions` 2.x. Projetos que usavam o núcleo fora de um app ASP.NET
Core (biblioteca de classes, console) passam a precisar do framework compartilhado do ASP.NET Core
instalado.

**Para quem implementa as interfaces** **[código]**
Os membros que tinham implementação padrão lançando `NotSupportedException` agora são obrigatórios:
`IFilterBuilder.BuildPredicate<T>(FilterNode)` e `BuildPredicate<T>(IDictionary, FilterNode?)`,
`ISortBuilder.ResolveSortKeys<T>`, `IPropertyPathProvider.GetPaths<T>(QueryableUsage)` e, em
`IPagedQueryService`, as sobrecargas com `QuerySpec<TEntity>` e `ApplyFilterKeysetAsync`.
`IPropertyPathProvider.GetPaths<T>()` virou o opcional (delega para `GetPaths<T>(QueryableUsage.All)`).
Os caminhos passaram de `List<PropertyInfo>` para `IReadOnlyList<PropertyInfo>`
(`IPropertyPathProvider`, `PathExtension.BuildPropertyPaths<T>`). Quem só usa as implementações da
biblioteca não é afetado.

## Depois de migrar

1. `dotnet build` sem erro nem aviso novo, testes passando.
2. Rode as requisições de verificação do `SKILL.md` (Passo 3).
3. Entregue à pessoa a lista das mudanças **[HTTP]** que se aplicam ao intervalo migrado, com o
   que precisa ser comunicado a quem consome a API.
4. Se o projeto ainda não trata erros de entrada como `400` fora do binder, proponha o tratamento
   descrito em `setup.md`, passo 5.
