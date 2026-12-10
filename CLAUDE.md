# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## O que é

`Queryable.DynamicFilter` — biblioteca NuGet (.NET 10) que traduz query string em filtro/ordenação/paginação sobre `IQueryable<T>`, via árvores de expressão. O repositório contém dois pacotes empacotáveis:

- **`Queryable.DynamicFilter`** (`src/Queryable/`) — núcleo: query spec, builders de filtro e ordenação, model binder, sem dependência de Entity Framework.
- **`Queryable.DynamicFilter.EntityFrameworkCore`** (`src/Queryable.EntityFrameworkCore/`) — integração com EF Core: `IPagedQueryService` e `PagedQueryService` para aplicar filtro/ordenação/paginação com projeção em DTO, reusando o núcleo via `ProjectReference`.

Ambos são publicados no NuGet, sem consumidores no repositório.

## Comandos

```bash
dotnet build                                                  # Debug; também gera .nupkg (GeneratePackageOnBuild=true)
dotnet build -c Release
dotnet pack src/Queryable/Queryable.csproj -c Release --no-build --output ./artifacts
dotnet pack src/Queryable.EntityFrameworkCore/Queryable.EntityFrameworkCore.csproj -c Release --no-build --output ./artifacts
```

**`dotnet pack` sozinho falha com `NU5026`** (dll não encontrada). `GeneratePackageOnBuild=true` quebra a ordem build→pack padrão, então sempre rode `dotnet build -c Release` antes e passe `--no-build` no pack. Existem agora dois projetos empacotáveis, ambos precisam de `dotnet pack`. O workflow de publicação faz exatamente isso.

Existem duas suítes de teste (xunit v3 sobre Microsoft.Testing.Platform, ligado em `global.json`): `tests/Queryable.Tests` (núcleo, sem EF Core) e `tests/Queryable.EntityFrameworkCore.Tests` (EF Core contra SQLite in-memory). Rodam com `dotnet test`; cobertura com `dotnet test -- --coverage --coverage-output-format cobertura`. Sem a seção `test` do `global.json`, o SDK 10 tenta o VSTest e falha. A suíte EF importa especificamente porque `List<T>.AsQueryable()` (LINQ-to-Objects) executa em memória `Expression`s que o EF Core não consegue traduzir para SQL — um teste que só passa pela suíte núcleo pode estar verde com uma expressão que quebra em produção contra um provider real; só a suíte EF pega erro de tradução.

Versões de pacote são centralizadas em `Directory.Packages.props` (`ManagePackageVersionsCentrally`) — `PackageReference` no `.csproj` vai **sem** `Version`.

Configuração de build em três camadas: `Directory.Build.props` (raiz: TFM, nullable, determinismo, `ContinuousIntegrationBuild` no CI), `src/Directory.Build.props` (metadados de pacote, XML de documentação, analyzers `latest-recommended`, MinVer e **validação de pacote**) e `tests/Directory.Build.props` (xunit v3). Os `.csproj` só têm o que é próprio de cada projeto. Propriedades condicionadas a `IsPackable` não funcionam no `Directory.Build.props` da raiz, porque ele é importado antes do corpo do `.csproj` — por isso a camada `src/`.

**Validação de pacote (`EnablePackageValidation`, só em Release):** o build compara a API pública com `PackageValidationBaselineVersion` (a última versão publicada) e falha numa quebra. Numa release major intencional, atualize o baseline ou gere o arquivo de supressão com `/p:ApiCompatGenerateSuppressionFile=true`. Localmente precisa das tags (`git fetch --tags`): sem tag, o MinVer gera `0.0.0-alpha` e a validação acusa versão de assembly menor que o baseline.

CI: `.github/workflows/ci.yml` roda build Release + as duas suítes em todo push na `main` e em PR.

## Arquitetura

O fluxo completo de uma requisição atravessa cinco arquivos e só faz sentido lido de ponta a ponta:

```
query string
  → QuerySpecModelBinder<T>      (Extensions/) monta QuerySpec<T> a partir de HttpContext.Request.Query
  → QuerySpec<T>                 (Core/) Filters + Sort + Page/PageSize/SkipTotalCount
  → QuerySpecApplier             (Core/) orquestra: Where(predicate) → ApplySort → (Skip/Take)
      ├→ FilterBuilder           (Builders/) query params → Expression<Func<T,bool>>
      └→ SortBuilder             (Builders/) "campo,-campo" → IOrderedQueryable<T>
           ambos resolvem nomes via
  → PathExtension.BuildPropertyPaths<T>()   (Extensions/)
```

**`PathExtension` é a fonte única da verdade sobre o que é endereçável.** Ele reflete `T` recursivamente e devolve `Dictionary<alias, List<PropertyInfo>>` (case-insensitive), onde a lista é a cadeia de propriedades a encadear com `Expression.Property`. Filtro e ordenação compartilham essa origem — reflexão + configuração fluente —, mas desde a Etapa 10 (`v10.12.0`) cada builder consulta a fatia do próprio uso: `FilterBuilder` pede `IPropertyPathProvider.GetPaths<T>(QueryableUsage.Filter)`, `SortBuilder` pede `GetPaths<T>(QueryableUsage.Sort)` (mais `GetSortExpressions<T>()`, ver "Configuração fluent" abaixo) — um alias restrito a um lado (`FilterOnly()`/`SortOnly()`) não aparece mais automaticamente no outro.

Pontos não óbvios do mapeamento:

- **`[Queryable]` é opcional e não restringe nada, por padrão.** A checagem `if (attr == null) continue;` está comentada em `src/Queryable/Extensions/PathExtension.cs:25-26`. Toda propriedade pública é filtrável/ordenável a menos que uma `QueryableConfiguration<TEntity>` chame `OnlyMapped()` para aquele tipo (ver "Configuração fluent" abaixo) — o `README.md` documenta isso como superfície de exposição da API e aponta para a seção de configuração fluent como forma de restringir.
- **Há três guardas contra ciclo/explosão na recursão.** (1) guarda de coleção: propriedade cujo tipo implementa `IEnumerable` (e não é `string`) entra no mapa de aliases, mas a recursão não desce nela — elimina o vetor clássico de recursão infinita em navegação bidirecional de EF (`Produto.Categoria`/`Categoria.Produtos`) e os aliases lixo de `List<T>` (`.capacity`, `.count`, `.item`); (2) guarda de ciclo por caminho: um tipo já presente no caminho atual não é reentrado — **de propósito é por caminho, não global**, porque uma guarda global quebraria ramos irmãos do mesmo tipo (ex.: `Pedido.EnderecoEntrega` e `Pedido.EnderecoCobranca`, ambos `Endereco`, que precisam continuar os dois mapeados); (3) `MaxDepth = 5`, rede de segurança extra independente das outras duas. A regra "é coleção" (implementa `IEnumerable` e não é `string`) vive num único lugar, `PathExtension.IsCollectionType` (internal), e é consumida também por `FilterBuilder.CompileCondition` e `SortBuilder.ApplySort`, que rejeitam alias resolvido para coleção com `ArgumentException` de mensagem clara (Etapa 9, issue #2 do GitHub) — antes disso, `?produtos=x` estourava `InvalidCastException` (500) dentro de `Convert.ChangeType`. A propriedade de coleção continua entrando no mapa de propósito (guarda (1) acima), não é removida: fechar essa porta fecharia também o caminho para um futuro `any`/`all` sobre os itens.
- Aliases aninhados usam ponto: `categoria.nome`. Chaves de filtro usam `campo__operador`; sem sufixo, o operador é `eq`.

Outros comportamentos que dependem de ler mais de um arquivo:

- `Apply` **sempre** ordena — sem `sort`, `SortBuilder` devolve `query.OrderBy(x => 0)`. Isso é o que torna `ApplyPaged` (`Skip`/`Take`) legítimo no provider. Não remova esse fallback. **Armadilha:** por ser `OrderBy` (não `ThenBy`), esse fallback descarta qualquer ordenação já aplicada à `query` antes de `Apply`/`ApplyFilterPaginatedAsync`; a ordenação padrão de uma listagem tem que ir dentro do `afterSpec` de `ApplyFilterPaginatedAsync` (que roda depois do `Apply` interno), e precisa ser condicional (`string.IsNullOrWhiteSpace(request.Sort) ? q.OrderBy(...) : q`) para não sobrescrever o `sort` pedido pelo cliente pelo mesmo motivo — ver `README.md`, seção "Armadilha: ordenação em `ApplyFilterPaginatedAsync`".
- `ApplyPaged` **não** chama `Apply`. O chamador encadeia os dois na ordem `Apply` → `CountAsync` → `ApplyPaged`, porque o total tem que ser contado sobre o conjunto filtrado e não paginado.
- `QuerySpec.Page`/`PageSize` ignoram atribuições `<= 0` no setter e mantêm o default (1 / 10). Não valide isso de novo na borda (decisão de design, documentada no XML das propriedades e no README — issue #9). O teto **superior** de `PageSize` é `FilterLimits.MaxPageSize` (default 1000), verificado por `FilterLimitValidator.ValidatePageSize` ao final de `QuerySpecModelBinder<T>.BuildSpec` e de `RequestQueryExtensions.ToQuerySpec<T>()` (logo, também em `PagedQueryService`), sobre o valor já normalizado pelo setter; lança `FilterLimitExceededException` com `FilterLimitKind.MaxPageSize`.
- **Conversão de valores é única e compartilhada entre operadores.** `ConvertScalar` (privado, em `FilterBuilder.cs`) trata `Guid`, enums, `DateOnly`/`TimeOnly`, `Nullable<>` e o literal `"null"`, e é chamado tanto por `ConvertValue` (operadores escalares) quanto por `BuildInExpression` (`in`). Essa unificação existe justamente para as duas rotinas não voltarem a divergir — ao mexer em conversão de valor, mexa em `ConvertScalar`, nunca duplique lógica em um dos dois chamadores.
- O binder aceita tanto `?nome=ana` quanto a forma `?Filters[nome]=ana` que o Swagger UI gera (regex `SwaggerFilterRegex`), e normaliza as chaves para minúsculas.
- `contains` só é aceito em `string`; qualquer outro tipo cai no `_ => throw NotSupportedException`.
- **Valores de filtro são parametrizados** (`FilterBuilder.Parameterize`, desde a 10.13.0): em vez de `Expression.Constant(valor)`, o valor fica num `ValueHolder<T>` e a expressão lê `holder.Value` — o mesmo formato de variável capturada em closure, que o EF Core extrai como `@p`. Com `Expression.Constant` direto o EF escreve literal no SQL e cada valor gera uma consulta nova. Não volte para `Expression.Constant` em valor vindo do cliente; `Fase1EfTests` prova o formato via `ToQueryString()`.
- `ConvertScalar` embrulha `FormatException`/`InvalidCastException`/`OverflowException` em `ArgumentException` (com campo e tipo): todo erro de entrada de filtro é `ArgumentException`, para um único `catch` na borda HTTP.

### Configuração fluent

`QueryableConfiguration<TEntity>` (base abstrata, com `For(...)`/`Ignore(...)`/`OnlyMapped()`/`ForSort<TKey>(...)`), `QueryablePropertyBuilder<TEntity>` (retornado por `For`, expõe `As(alias)`/`FilterOnly()`/`SortOnly()`), `QueryableSortExpressionBuilder<TEntity>` (retornado por `ForSort`, expõe só `As(alias)`), `QueryableUsage` (`[Flags] enum { Filter = 1, Sort = 2, All = Filter | Sort }`, `Queryable.Configuration`) e `QueryableConfigurationRegistry` moram em `src/Queryable/Configuration/`. A configuração entra no pipeline pelo `IPropertyPathProvider` (o ponto de extensão criado na Etapa 1): `ReflectionPropertyPathProvider` (`src/Queryable/Extensions/ReflectionPropertyPathProvider.cs`) é quem consulta o registry e compõe o mapa final por tipo, não `QueryableConfiguration<TEntity>`.

**Etapa 10 (`v10.12.0`, issues #5 e #8 do GitHub) — filtro e ordenação passam a poder ser restringidos independentemente.** `For(x => x.Prop)` sem qualificador continua filtrando e ordenando (comportamento anterior, inalterado); `.FilterOnly()` restringe o alias a `WHERE`, `.SortOnly()` a `ORDER BY` — encadeáveis com `As(...)` em qualquer ordem, last-write-wins se chamados em sequência. `ForSort<TKey>(p => expressão).As(alias)` cobre ordenação por expressão arbitrária que não é uma cadeia de propriedades (coalesce, concatenação, cálculo) — nunca é filtrável, e `As(...)` é obrigatório: `Build()` lança `InvalidOperationException` se um `ForSort(...)` ficar sem alias, porque não há como derivar um nome textual padrão de uma expressão qualquer. `ForSort` é genérico em `TKey`, não `Expression<Func<T, object>>`, de propósito: um `Convert` para `object` quebraria a tradução do `OrderBy`/`ThenBy` para SQL em providers como o EF Core — provado contra SQLite na suíte EF.

`IPropertyPathProvider` ganhou dois *default interface methods* (mesma técnica aditiva das Etapas 2/4/6, para não quebrar implementações externas escritas antes deles existirem): `GetPaths<T>(QueryableUsage)` (default delega a `GetPaths<T>()`, ignorando o parâmetro) e `GetSortExpressions<T>()` (default devolve dicionário vazio). `ReflectionPropertyPathProvider` sobrescreve os dois com a resolução real. Ordem de resolução em `SortBuilder.ApplySort`: expressão de `ForSort` (`GetSortExpressions<T>()`) > alias mapeado > automático por reflexão — cada campo do `sort=` é primeiro procurado nas expressões configuradas antes de cair no mapa de caminhos. `FilterBuilder` só consulta `GetPaths<T>(QueryableUsage.Filter)`, nunca `GetSortExpressions`.

**Ordem de composição em `ReflectionPropertyPathProvider.BuildFinalMap<T>`** (comportamento não óbvio, atualizado na Etapa 10 — o método agora recebe `usage: QueryableUsage`):

1. Mapa automático por reflexão (`PathExtension.BuildPropertyPaths<T>`), como sempre — aliases automáticos são sempre `QueryableUsage.All`, então sobrevivem a qualquer `usage` pedido sem filtragem adicional.
2. Remove as entradas correspondentes a `Ignore(...)`.
3. Aplica os aliases configurados (`For(...).As(...)`) **cujo `Uso` contém todos os bits de `usage`** (`(par.Value.Uso & usage) == usage`), sobrescrevendo os automáticos de mesmo nome — mas sem remover o alias automático aninhado, que continua resolvendo em paralelo (decisão de produto: permite migrar o alias no frontend sem quebrar o contrato HTTP num único deploy). Com `usage == All` (chamada sem parâmetro), só entram aliases configurados como `All` — um alias `FilterOnly`/`SortOnly` **nunca** aparece no mapa `All`: **interseção, não união**, decisão deliberada, porque `GetPaths<T>()` sem parâmetro é o mapa "seguro nos dois usos", não a soma dos dois mapas parciais. Um alias configurado cujo uso **não** contém o `usage` pedido não é só pulado: toda entrada automática com caminho estruturalmente equivalente (`CaminhoEquivalente`, o mesmo helper de `Ignore`) é removida do mapa daquele uso — senão `For(p => p.Preco).SortOnly()` sem `As` deixaria `preco`/`valor` filtráveis pelo alias automático. Defeito encontrado pela suíte EF (`AliasUsageEfTests`) na Etapa 10, antes do release; os testes do núcleo não pegaram porque todos usavam `As(...)`.

O cache é por `(Type, QueryableUsage)` (`ConcurrentDictionary<(Type, QueryableUsage), ...>`), separado do cache de `GetSortExpressions<T>()` (`ConcurrentDictionary<Type, ...>` à parte, já que expressões de `ForSort` não variam por `usage`) — `FilterBuilder`/`SortBuilder`/consultas com `usage` diferente para o mesmo tipo não competem pela mesma entrada nem recalculam a varredura por reflexão uma da outra.

`For(c => c.Produtos.Count)` (Etapa 9, issue #3) é o único recurso de coleção suportado hoje: `Count` é propriedade, então o extrator de caminhos aceita a cadeia normalmente e o alias resultante é filtrável/ordenável como qualquer escalar, traduzido pelo EF Core para uma subconsulta correlacionada — coberto por `ColecaoTests` nas duas suítes (núcleo e EF Core). `For(c => c.Produtos.Any(...))` continua rejeitado pelo extrator (`Any` é chamada de método, não propriedade). Por causa disso, o modelo EF de teste (`tests/Queryable.EntityFrameworkCore.Tests/TestModels.cs`) passou a ter `Categoria.Produtos` (navegação bidirecional).
4. Se `OnlyMapped()` foi chamado para o tipo, descarta tudo que não veio do passo 3.

A remoção de `Ignore(...)` (`RemoverCaminhosIgnorados`/`CaminhoEquivalente` em `ReflectionPropertyPathProvider.cs`) compara **estruturalmente pela cadeia de `PropertyInfo`** (`DeclaringType` + `Name` de cada segmento), não pelo texto do alias — comparar por string falharia para propriedades que têm alias diferente via `[Queryable("...")]`.

`QueryableConfigurationRegistry` é `Singleton` no DI (registrado por `ServiceCollectionExtensions.AddQueryableDynamicFilter`/`AddQueryableConfiguration`/`AddQueryableConfigurationsFromAssembly`, todos encadeáveis entre si em qualquer ordem — os três compartilham a mesma instância via `ObterOuCriarRegistry`), pela mesma razão do provider: configuração e cache são de aplicação, decididos na inicialização, não por requisição. `Register`/`RegistrarFonte` **não são idempotentes**: chamar de novo para o mesmo `TEntity` substitui a configuração anterior (last-write-wins), diferente de `AddQueryableDynamicFilter`, que usa `TryAddSingleton`/`TryAddScoped`. Consequência prática: registre a configuração fluente **antes** do primeiro uso de `IPropertyPathProvider`/`IFilterBuilder`/`ISortBuilder` — o mapa é cacheado por `Type` na primeira resolução (`ConcurrentDictionary.GetOrAdd`), então configurar um tipo depois de já ter sido consultado não tem efeito.

### RequestQuery e camada Entity Framework Core

`RequestQuery` (Core/) é um modelo achatado alternativo para requisições que recebem os parâmetros de filtro, ordenação e paginação como campos simples (ex.: corpo de request, DTO de query string única) em vez do formato posicional baseado em dicionário. Converte-se para `QuerySpec<T>` via `RequestQueryExtensions.ToQuerySpec<T>()`, que então é aplicado normalmente pelo núcleo.

Regra crítica de separador em `QueryFilter`: usa `;` quando a string contém esse caractere, senão `,`. Isso evita colisão com o operador `in`, cujo valor é CSV (ex.: `"id__in=1,2,3;ativo=true"`).

`IPagedQueryService` (Queryable.EntityFrameworkCore) fornece `ApplyFilterPaginatedAsync<TEntity, TDto>` em duas sobrecargas:
- **Com projeção explícita**: `Expression<Func<TEntity, TDto>>` passado pelo chamador.
- **Com `IProjectable`**: `TDto` implementa `IProjectable<TEntity, TDto>` e expõe a projeção como membro estático; resolve em tempo de compilação, sem reflexão.

Por que `IProjectable` mora no núcleo e não no pacote EF? Porque um assembly de DTOs/Contracts pode declarar a projeção sem referenciar Entity Framework, permitindo compartilhamento com clientes que usam apenas o núcleo. Isso resolve o acoplamento com EF, não com o domínio: implementar `IProjectable<TEntity, TDto>` fecha o genérico sobre a entidade e obriga o assembly de DTOs a referenciar o de domínio; quando isso não é aceitável (contratos isolados do domínio), a alternativa é declarar a projeção explícita (`Expression<Func<TEntity,TDto>>`) numa classe estática na camada de aplicação e usar a sobrecarga com `projection` explícita.

`PagedQueryService` reutiliza `ApplyPaged` e `ToPagedResult` do núcleo em vez de reimplementar Skip/Take, respeita `SkipTotalCount` (omite `COUNT` quando `true`), e aplica `AsNoTracking` automaticamente.

### Colisão de namespace

O namespace raiz é `Queryable`, o que sombreia `System.Linq.Queryable`. `SortBuilder.cs` precisa escrever `typeof(System.Linq.Queryable)` por extenso para invocar `OrderBy`/`ThenBy` por reflexão. Espere esse atrito ao mexer em qualquer código que use LINQ por reflexão.

Da mesma forma, no pacote EF Core o namespace `Queryable.EntityFrameworkCore` colide com `Microsoft.EntityFrameworkCore`. `PagedQueryService.cs` usa `using global::Microsoft.EntityFrameworkCore;` para que extensões como `CountAsync`, `ToListAsync` e `AsNoTracking` resolvam corretamente.

## Publicação no NuGet

`.github/workflows/publish.yml` dispara em tag `v*`: build Release → `dotnet test` (as duas suítes precisam passar) → pack dos DOIS projetos → `NuGet/login@v1` (OIDC, sem secret, user `samueldias21`) → `dotnet nuget push --skip-duplicate` → GitHub Release com notas geradas (`gh release create --generate-notes`, por isso o job tem `contents: write`).

Ambos os pacotes (`Queryable.DynamicFilter` e `Queryable.DynamicFilter.EntityFrameworkCore`) compartilham a mesma versão, derivada da tag, então saem sempre em par.

**A versão vem do MinVer, derivada da tag git** — não existe mais `<Version>` no csproj. Publicar é:

```bash
git tag v10.1.1 && git push --tags
```

A última versão **já publicada no nuget.org é `10.1.0`** (o `<Version>` que estava no csproj, `10.0.0`, estava defasado). A primeira tag precisa ser maior que `10.1.0`, senão você publica uma versão que fica atrás da corrente.

Consequências práticas:

- `MinVerTagPrefix` é `v`; sem tag alcançável a versão é `0.0.0-alpha.0.<height>`.
- `MinVerSkip` está ligado em Debug, então `dotnet build` local não paga o custo do MinVer nem produz versão de release.
- O checkout do workflow usa `fetch-depth: 0` porque o MinVer precisa do histórico e das tags. Não reduza isso.
- OIDC depende da policy de *trusted publishing* `queryable_dynamic_filter` no nuget.org (owner `samueldias21` → `SamuelGFDias/Queryable`, workflow `publish.yml`, environment `production`). A policy do `audit_log` não cobre este repo.
- A policy valida o claim `environment`, por isso o job declara `environment: production`. Se um dos dois lados mudar, o outro tem que mudar junto, ou o `NuGet/login@v1` falha na autenticação.
- O `README.md` **não** fixa versão: o comando de instalação é `dotnet add package Queryable.DynamicFilter` (resolve a última) e a versão corrente aparece via badge do shields.io. Não reintroduza `--version` num exemplo — vira documentação que apodrece a cada release. `img.shields.io` e os badges de workflow do GitHub estão na allowlist de imagens do nuget.org, então renderizam nos dois lugares.

## Git

O repositório publica em **dois remotes**: `origin` tem duas push URLs (GitHub `SamuelGFDias/Queryable` + GitLab `ses-rj/desenvolvimento/libs/dotnet/queryable`), então um `git push` normal envia para os dois. O `fetch` vem do GitHub; o remote extra `gitlab` existe para buscar o lado do GitLab. Tags também vão para os dois — só o GitHub Actions reage a elas.

O CI do GitLab (`.gitlab-ci.yml`) delega ao pipeline compartilhado `ses-rj/ci-cd/pipelines` (`simple-ci/manifests/v1/v1.yml`) e não tem configuração local.

Mensagens de commit seguem `AGENTS.md`: `<ícone> Queryable - <categoria>: <descrição>` em português, com categorias fixas (`feat` ✨, `bugfix` 🐛, `refactor` ♻️, `remove` 🔥, `chore` 🧹, `docs` 📚, `test` 🧪, `build` ⚙️, `ci` 🔧, `deps` 📦, `perf` 🚀, `style` 🎨). Até `v10.3.0` (commits até `77e1f07`), `AGENTS.md` grafava o prefixo `Qeryable` (sem o "u") e o histórico é inconsistente entre `Qeryable` e `Queryable`; a partir daqui `AGENTS.md` foi corrigido para `Queryable` e commits novos devem usar essa grafia. O histórico antigo não foi reescrito.

## Skill para consumidores

`skills/queryable-dynamicfilter/` (fora de `.claude/`, de propósito: não é skill de desenvolvimento deste repositório) é uma skill para quem **usa** os pacotes: `SKILL.md` guia setup inicial e migração, `references/setup.md` tem o passo a passo de configuração e `references/migracao.md` as mudanças de comportamento versão a versão desde `10.1.0`. O `README.md` aponta para ela com URLs absolutas do GitHub (o README vai para o nuget.org, onde link relativo quebra). A cada release, acrescente a versão nova em `migracao.md` — a skill `queryable-release` lembra disso.

## Repomix

`repomix.config.json` empacota o repo em Markdown para consumo por LLM. `.repomixignore` exclui `Queryable.slnx` e as saídas do próprio repomix; a config atual gera `repomix-output.md`, que é gitignorado.

## Propostas em aberto

`docs/proposta-filtros-compostos.md` propõe filtros compostos (OR, agrupamento, NOT) em quatro fases. **A fase 1 (árvore + adaptador + compilador) está implementada** (Etapa 2 de `docs/plano-implementacao.md`, `v10.4.0`): os records `FilterNode`/`FilterCondition`/`FilterGroup`/`FilterNot` existem em `Queryable.Filtering` (`src/Queryable/Filtering/FilterNode.cs`); `FilterBuilder.BuildPredicate<T>(IDictionary<string,string>)` (Builders/`FilterBuilder.cs`) passa a delegar internamente para um adaptador (`Dictionary → FilterGroup(And, ...)`) e um compilador recursivo `FilterNode → Expression`, com assinatura e resultado observável idênticos ao comportamento anterior; `IFilterBuilder` ganhou `BuildPredicate<T>(FilterNode)` como *default interface method*, sobrescrito por `FilterBuilder` com a compilação real. Grupo `AND` vazio compila para predicado sempre verdadeiro (igual ao dicionário vazio hoje); grupo `OR` vazio compila para predicado sempre falso (elemento neutro de uma disjunção sem termos — decisão da Etapa 2, não estava explícita na proposta). Desde a Etapa 8 (`v10.10.0`, issue #1), `FilterGroup` sobrescreve `Equals`/`GetHashCode` para comparar `Children` por valor, elemento a elemento e na ordem — a igualdade sintetizada do `record` comparava a lista por referência e duas árvores idênticas eram "diferentes"; `FilterCondition`/`FilterNot` já eram por valor de fábrica.

**A fase 2 (porta JSON) também está implementada** (Etapa 4 do plano). `QuerySpec<T>.Filter` e `RequestQuery.Filter` (ambos `Queryable.Filtering.FilterNode?`, default `null`) recebem a árvore composta a partir de um corpo JSON. A desserialização é feita por `FilterNodeJsonConverter` (`src/Queryable/Filtering/FilterNodeJsonConverter.cs`), anotado diretamente em `FilterNode` via `[JsonConverter(typeof(FilterNodeJsonConverter))]` — não precisa ser registrado em `JsonSerializerOptions` pelo chamador. O polimorfismo é resolvido **por presença de campo no objeto JSON** (`field` ⇒ `FilterCondition`; `logic`+`children` ⇒ `FilterGroup`; `not` ⇒ `FilterNot`), sem discriminador `$type`; `operator` ausente assume `"eq"`; nomes de campo e o valor de `logic` são case-insensitive; uma condição folha na raiz é aceita sem precisar de grupo em volta (comportamento provado em `tests/Queryable.Tests/FilterNodeJsonTests.cs`).

`QuerySpecApplier.Apply` (`src/Queryable/Core/QuerySpecApplier.cs`) passa a chamar `filterBuilder.BuildPredicate<T>(spec.Filters, spec.Filter)`. Regra de combinação: se `Filter` for `null`, o comportamento é idêntico ao anterior à Etapa 4 — só `Filters` é considerado; se os dois estiverem preenchidos, o predicado final é `AND(Filters, Filter)`, nunca um sobrescreve o outro. `IFilterBuilder` ganhou a sobrecarga `BuildPredicate<T>(IDictionary<string,string> queryParams, FilterNode? filter)` como *default interface method* — pelo mesmo motivo de `BuildPredicate<T>(FilterNode)` na fase 1: aditivo, para não quebrar implementações externas de `IFilterBuilder` escritas antes desta sobrecarga existir (a implementação padrão do DIM só sabe lidar com `filter is null`; com `filter` preenchido, lança `NotSupportedException` a menos que seja sobrescrita). O adaptador que converte o dicionário legado em árvore (`ToFilterTree`) continua **privado** em `FilterBuilder` — não é parte da API pública, de propósito, porque é um detalhe de implementação da unificação dos dois caminhos de compilação, não um formato de transporte a ser exposto.

**A fase 3 (mini-linguagem textual) também está implementada** (Etapa 5 do plano). `FilterExpressionParser.Parse(string)` (`src/Queryable/Filtering/FilterExpressionParser.cs`) interpreta a gramática da seção 4 da proposta com um parser recursivo descendente próprio, sobre tokens produzidos por `FilterExpressionTokenizer` (`src/Queryable/Filtering/FilterExpressionTokenizer.cs`) — que resolve aspas/escape (`\"` e `\\`, únicos suportados) e reconhece `and`/`or`/`not` como palavra-chave só quando aparecem como token isolado fora de aspas. Erro de sintaxe lança `FilterExpressionSyntaxException` (`src/Queryable/Filtering/FilterExpressionSyntaxException.cs`), especialização de `ArgumentException` com a propriedade `Position` (1-based, posição aproximada do erro na string de entrada).

O parâmetro de query string é **`filter`**: `QuerySpecModelBinder<T>.BuildSpec` (`src/Queryable/Extensions/QuerySpecModelBinder.cs`) ganhou um ramo dedicado para ele — `filter` **nunca** cai no fallback que popula `spec.Filters`, porque não é uma chave `campo__operador=valor`. Aproveitando essa etapa, a lógica de `BindModelAsync` foi extraída para `BuildSpec(IEnumerable<KeyValuePair<string, StringValues>>)`, método estático testável sem `HttpContext`/`ModelBindingContext` fake; `BindModelAsync` agora é só um adaptador fino que repassa `bindingContext.HttpContext.Request.Query` para `BuildSpec`. Em `RequestQuery`, a propriedade equivalente é `FilterExpression` (`string?`), interpretada por `RequestQueryExtensions.ToQuerySpec<T>()`.

`FilterOperators` (`src/Queryable/Filtering/FilterOperators.cs`) passou a ser a **fonte única** dos operadores suportados, consumida tanto por `FilterBuilder.ParseKey` (query string legada) quanto pelo parser da mini-linguagem — os dois pararam de manter cópia própria da lista, evitando divergência silenciosa entre os dois caminhos. `FilterOperators.All` vem **ordenado por comprimento decrescente** de propósito: sem essa ordem, ao casar o sufixo `__operador` de uma chave, `gt` seria testado antes de `gte` e `campo__gte=1` seria fatiado errado (campo cortado no lugar errado, operador errado).

Regra de combinação em `RequestQueryExtensions.ToQuerySpec<T>()`: se `RequestQuery.Filter` (árvore JSON) e `RequestQuery.FilterExpression` (mini-linguagem) vierem preenchidos juntos, `QuerySpec<T>.Filter` recebe `FilterGroup(FilterLogic.And, [Filter, filtro-da-expressão])` — nunca um sobrescreve o outro; se só um estiver preenchido, esse valor passa para `QuerySpec<T>.Filter` sem alteração.

**A fase 4 (limites de profundidade/tamanho + validação com 400) também está implementada** (Etapa 6 do plano). Com isso, **as quatro fases da proposta de filtros compostos estão concluídas.** `FilterLimits`, `FilterLimitValidator` e `FilterLimitExceededException` (`src/Queryable/Filtering/`) formam os tetos de segurança aplicados a uma árvore `FilterNode` vinda de cliente externo, antes de qualquer compilação para `Expression`. `FilterLimits` tem cinco propriedades mutáveis, todas com default: `MaxDepth = 6` (profundidade de aninhamento de `FilterGroup`/`FilterNot`), `MaxNodes = 100` (total de nós na árvore, somados recursivamente), `MaxExpressionLength = 4096` (tamanho em caracteres da string da mini-linguagem), `MaxInItems = 200` (itens na lista CSV de uma condição `in`) — os quatro da seção 7 da proposta — e `MaxPageSize = 1000` (Etapa 7, issue #9; protege volume da página, não complexidade do filtro). `FilterLimitExceededException` é uma especialização de `ArgumentException` com `Limit` (`FilterLimitKind`), `Found` e `Allowed`.

`FilterLimitValidator.Validate` é **iterativo de propósito, com uma `Stack<T>` explícita no heap, não recursivo.** Um validador recursivo estouraria a própria pilha de chamadas exatamente na árvore patológica que ele existe para rejeitar — trocaria um `400` previsível (`FilterLimitExceededException`) por um `StackOverflowException` não recuperável no processo. Isso é o mesmo raciocínio, aplicado a uma nova classe, por trás da guarda de ciclo por caminho de `PathExtension` (ver "Arquitetura" acima), mas aqui o vetor de ataque é profundidade de árvore controlada pelo cliente, não navegação de propriedades.

Quatro pontos de validação, cada um cobrindo uma origem: (1) `FilterExpressionParser.Parse` verifica `MaxExpressionLength` sobre a string bruta, **antes de tokenizar** — rejeita por tamanho mesmo uma entrada sintaticamente inválida, sem gastar tempo de parsing nela; ao final, valida a árvore montada com `FilterLimitValidator.Validate` antes de devolvê-la. (2) `FilterNodeJsonConverter.Read` valida a árvore completa logo após desserializá-la, antes de devolvê-la ao chamador — é o único ponto que cobre **todo** `FilterNode` que passa pelo `System.Text.Json`, incluindo um `[FromBody] QuerySpec<T>` desserializado direto pelo model binder de JSON do ASP.NET Core, sem passar por `QuerySpecModelBinder<T>.BuildSpec` nem por `RequestQueryExtensions.ToQuerySpec`. (3) `QuerySpecModelBinder<T>.BuildSpec` revalida `spec.Filter` já combinado (proveniente do parse de `filter`) ao final. (4) `RequestQueryExtensions.ToQuerySpec<T>()` revalida `spec.Filter` já combinado — `CombineFilters` soma `RequestQuery.Filter` (árvore JSON) com o resultado do parse de `RequestQuery.FilterExpression` em `FilterGroup(And, [...])` antes da revalidação final. Os pontos (3) e (4) existem porque `Filter` e `FilterExpression` podem, cada um isoladamente, caber nos limites e a combinação estourar um teto — só a árvore final já combinada garante cobertura.

`FilterNodeJsonConverter` tem dois construtores: o sem argumentos (exigido pelo `System.Text.Json` para o atributo `[JsonConverter]` de `FilterNode` — um construtor primário com parâmetro opcional **não** serve, em IL é construtor de 1 parâmetro e o STJ falha com "does not have a public parameterless constructor") usa `FilterLimits.Default`; `FilterNodeJsonConverter(FilterLimits?)` usa os limites dados. Como o STJ dá precedência a um conversor em `JsonSerializerOptions.Converters` sobre o atributo do tipo, `JsonSerializerOptionsExtensions.AddQueryableFilterLimits(options, limits)` (`src/Queryable/Extensions/`) registra a instância configurada, idempotente (remove qualquer `FilterNodeJsonConverter` anterior). O núcleo não referencia `Microsoft.AspNetCore.App` (só `Mvc.Abstractions`), então **não** há auto-registro nas `JsonOptions` do MVC/Minimal API — o consumidor liga com `services.AddOptions<JsonOptions>().Configure<FilterLimits>(...)`, snippet no README. Sem esse registro, vale o comportamento anterior (Etapa 6): o conversor barra pelos defaults e os pontos (3)/(4) só conseguem **apertar** os limites, nunca afrouxar. Era a issue #7, que estava documentada erradamente como limitação intransponível.

`PagedQueryService` (pacote EF Core) recebe `FilterLimits? limits = null` no construtor primário e repassa a `RequestQuery.ToQuerySpec<TEntity>(limits)` — resolvido pelo DI, usa o registrado; instanciado à mão sem o argumento (como fazem os testes), cai em `FilterLimits.Default`. Foi a correção da issue #6 do GitHub: antes, `ToQuerySpec` era chamado sem `limits` e o serviço validava sempre contra os defaults, ignorando `AddQueryableDynamicFilter(Action<FilterLimits>)` silenciosamente. Armadilha correlata: `AddQueryableDynamicFilterEfCore()` chama `AddQueryableDynamicFilter()` sem parâmetros (`TryAddSingleton` dos defaults), então a sobrecarga configurada precisa vir **antes** dela no encadeamento, senão é ignorada. `PagedQueryService` é o único chamador de `ToQuerySpec` no repositório.

`QuerySpecModelBinder<T>.BindModelAsync` resolve `FilterLimits` de `HttpContext.RequestServices` (caindo para `FilterLimits.Default` se nada estiver registrado) e captura `FilterExpressionSyntaxException`/`FilterLimitExceededException`, convertendo-as em `ModelState`/`ModelBindingResult.Failed()` — com `[ApiController]`, isso vira `400` automaticamente. `BuildSpec`, em contraste, continua **lançando** as duas exceções — decisão deliberada para que a lógica de montagem do `QuerySpec<T>` permaneça testável sem infraestrutura web (`HttpContext`/`ModelBindingContext` fake); é `BindModelAsync`, a borda HTTP, quem decide converter em erro de modelo, não `BuildSpec`.

`docs/proposta-quantificadores-colecao.md` propõe `any`/`all` sobre coleções (nó `FilterQuantifier`, sintaxe nas duas portas — JSON e mini-linguagem, resolução de caminhos relativa ao item, limites próprios e tradução para `EXISTS`); não implementada; issue #4 do GitHub fica aberta apontando para ela.
