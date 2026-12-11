namespace Queryable.DynamicFilter.Filtering;

/// <summary>
/// Percorre uma árvore <see cref="FilterNode"/> já montada e verifica os tetos de
/// <see cref="FilterLimits"/> que dependem da árvore (<see cref="FilterLimits.MaxDepth"/>,
/// <see cref="FilterLimits.MaxNodes"/> e <see cref="FilterLimits.MaxInItems"/>) — o quarto teto,
/// <see cref="FilterLimits.MaxExpressionLength"/>, é verificado sobre a string bruta da
/// mini-linguagem, antes de existir árvore para percorrer (ver
/// <see cref="FilterExpressionParser.Parse(string,FilterLimits?)"/>).
/// </summary>
/// <remarks>
/// <b>Por que a travessia é iterativa, com pilha explícita, em vez de recursiva.</b> O próprio
/// problema que esta classe existe para evitar — uma árvore cliente-controlada profundamente
/// aninhada, usada como vetor de negação de serviço — não pode ser reproduzido pela validação em
/// si: uma implementação recursiva ingênua estouraria a pilha de chamadas exatamente na árvore
/// patológica que deveria ser rejeitada com um erro controlado (<see cref="FilterLimitExceededException"/>),
/// trocando um 400 previsível por um <see cref="StackOverflowException"/> não recuperável no
/// processo. A pilha (<see cref="Stack{T}"/>) mantida aqui vive no heap, não na pilha de
/// chamadas, então seu tamanho não é limitado pelo espaço de pilha do thread.
/// </remarks>
public static class FilterLimitValidator
{
    /// <summary>
    /// Valida <paramref name="root"/> contra <paramref name="limits"/> (ou
    /// <see cref="FilterLimits.Default"/>, quando <c>null</c>). Não faz nada quando a árvore está
    /// dentro de todos os tetos; lança <see cref="FilterLimitExceededException"/> assim que
    /// encontra o primeiro nó que viola algum deles — a ordem de detecção entre os diferentes
    /// tetos não é garantida (depende da ordem de travessia), mas o primeiro problema encontrado
    /// é sempre reportado com precisão (o tipo de teto, o valor encontrado e o permitido).
    /// </summary>
    /// <exception cref="ArgumentNullException">Quando <paramref name="root"/> é <c>null</c>.</exception>
    /// <exception cref="FilterLimitExceededException">
    /// Quando a profundidade de aninhamento, o número total de nós, ou a quantidade de itens de
    /// alguma lista do operador <c>in</c> excede o respectivo teto.
    /// </exception>
    public static void Validate(FilterNode root, FilterLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(root);

        limits ??= FilterLimits.Default;

        var pending = new Stack<(FilterNode Node, int Depth, int QuantifierDepth)>();
        pending.Push((root, 1, 0));

        int nodeCount = 0;

        while (pending.Count > 0)
        {
            (FilterNode node, int depth, int quantifierDepth) = pending.Pop();

            nodeCount++;
            if (nodeCount > limits.MaxNodes)
                throw new FilterLimitExceededException(
                    FilterLimitKind.MaxNodes,
                    nodeCount,
                    limits.MaxNodes,
                    $"Árvore de filtro excede o número máximo de nós permitido: encontrado " +
                    $"(pelo menos) {nodeCount}, permitido {limits.MaxNodes}.");

            if (depth > limits.MaxDepth)
                throw new FilterLimitExceededException(
                    FilterLimitKind.MaxDepth,
                    depth,
                    limits.MaxDepth,
                    $"Árvore de filtro excede a profundidade máxima de aninhamento permitida: " +
                    $"encontrado {depth}, permitido {limits.MaxDepth}.");

            switch (node)
            {
                case FilterCondition condition:
                    ValidateInItems(condition, limits);
                    break;

                case FilterGroup group:
                    foreach (FilterNode child in group.Children)
                        pending.Push((child, depth + 1, quantifierDepth));
                    break;

                case FilterNot not:
                    pending.Push((not.Inner, depth + 1, quantifierDepth));
                    break;

                case FilterQuantifier quantifier:
                    if (quantifierDepth + 1 > limits.MaxQuantifierDepth)
                        throw new FilterLimitExceededException(
                            FilterLimitKind.MaxQuantifierDepth,
                            quantifierDepth + 1,
                            limits.MaxQuantifierDepth,
                            $"Filtro excede o aninhamento máximo de quantificadores any/all: encontrado " +
                            $"{quantifierDepth + 1}, permitido {limits.MaxQuantifierDepth}.");

                    if (quantifier.Inner is not null)
                        pending.Push((quantifier.Inner, depth + 1, quantifierDepth + 1));
                    break;

                default:
                    throw new NotSupportedException($"Tipo de nó '{node.GetType().Name}' não suportado.");
            }
        }
    }

    /// <summary>
    /// Valida o número de campos de <paramref name="sort"/> (separados por vírgula) contra
    /// <see cref="FilterLimits.MaxSortFields"/>. Nulo ou vazio não é erro.
    /// </summary>
    /// <exception cref="FilterLimitExceededException">Quando há mais campos que o teto.</exception>
    public static void ValidateSort(string? sort, FilterLimits? limits = null)
    {
        if (string.IsNullOrWhiteSpace(sort))
            return;

        limits ??= FilterLimits.Default;

        int fields = sort.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Length;
        if (fields > limits.MaxSortFields)
            throw new FilterLimitExceededException(
                FilterLimitKind.MaxSortFields,
                fields,
                limits.MaxSortFields,
                $"Ordenação excede o número máximo de campos permitido: encontrado {fields}, " +
                $"permitido {limits.MaxSortFields}.");
    }

    /// <summary>
    /// Valida <paramref name="pageSize"/> contra <see cref="FilterLimits.MaxPageSize"/> (de
    /// <paramref name="limits"/>, ou <see cref="FilterLimits.Default"/> quando <c>null</c>).
    /// Chame com o valor já normalizado pelo setter de <c>QuerySpec&lt;T&gt;.PageSize</c> — este
    /// método só verifica o teto superior; valores menores ou iguais a zero não são erro aqui.
    /// </summary>
    /// <exception cref="FilterLimitExceededException">Quando <paramref name="pageSize"/> excede o teto.</exception>
    public static void ValidatePageSize(int pageSize, FilterLimits? limits = null)
    {
        limits ??= FilterLimits.Default;

        if (pageSize > limits.MaxPageSize)
            throw new FilterLimitExceededException(
                FilterLimitKind.MaxPageSize,
                pageSize,
                limits.MaxPageSize,
                $"Tamanho de página excede o máximo permitido: pedido {pageSize}, permitido {limits.MaxPageSize}.");
    }

    /// <summary>
    /// Conta os itens da lista CSV de uma <see cref="FilterCondition"/> com
    /// <c>Operator == "in"</c> (comparação exata, mesmo critério usado pelo compilador em
    /// <c>Queryable.DynamicFilter.Builders.FilterBuilder</c> para reconhecer o operador) e valida contra
    /// <see cref="FilterLimits.MaxInItems"/>.
    /// </summary>
    private static void ValidateInItems(FilterCondition condition, FilterLimits limits)
    {
        if (!FilterOperators.IsList(condition.Operator))
            return;

        int itemCount = string.IsNullOrEmpty(condition.Value)
            ? 0
            : condition.Value.Split(',').Length;

        if (itemCount > limits.MaxInItems)
            throw new FilterLimitExceededException(
                FilterLimitKind.MaxInItems,
                itemCount,
                limits.MaxInItems,
                $"Lista do operador '{condition.Operator}' no campo '{condition.Field}' excede a quantidade " +
                $"máxima de itens permitida: encontrado {itemCount}, permitido {limits.MaxInItems}.");
    }
}
