using System.Text.Json;
using System.Text.Json.Serialization;

namespace Queryable.DynamicFilter.Filtering;

/// <summary>
/// Conversor JSON polimórfico para <see cref="FilterNode"/>. Resolve o tipo concreto do nó por
/// <b>presença de campo</b> (sem discriminador <c>$type</c> explícito), para o JSON continuar
/// legível para quem o monta manualmente no frontend:
/// <list type="bullet">
/// <item><description>objeto com <c>field</c> ⇒ <see cref="FilterCondition"/>
/// (<c>operator</c> ausente ou vazio assume <c>"eq"</c>; <c>value</c> é obrigatório).</description></item>
/// <item><description>objeto com <c>logic</c> + <c>children</c> ⇒ <see cref="FilterGroup"/>
/// (<c>logic</c> aceita <c>"and"</c>/<c>"or"</c>, sem diferenciar maiúsculas/minúsculas).</description></item>
/// <item><description>objeto com <c>not</c> (objeto único) ⇒ <see cref="FilterNot"/>.</description></item>
/// </list>
/// Nomes de propriedade JSON são reconhecidos sem diferenciar maiúsculas/minúsculas. Um nó de
/// raiz que já é uma condição folha (<c>{ "field": ..., "value": ... }</c>, sem <c>logic</c>) é
/// aceito diretamente — não é obrigatório embrulhá-lo em um grupo.
/// </summary>
/// <remarks>
/// <b>Limites de segurança.</b> Depois de montar a árvore completa, <see cref="Read"/> valida o
/// resultado com <see cref="FilterLimitValidator"/> (<see cref="FilterLimits.MaxDepth"/>,
/// <see cref="FilterLimits.MaxNodes"/>, <see cref="FilterLimits.MaxInItems"/>) antes de devolvê-la
/// ao chamador — nenhuma árvore fora dos tetos chega a ser compilada para
/// <see cref="System.Linq.Expressions.Expression"/>. Este conversor é o ponto de validação
/// escolhido para a porta JSON porque é o único lugar que garante cobertura de <b>todo</b> valor
/// de tipo <see cref="FilterNode"/> desserializado pelo <c>System.Text.Json</c> — a anotação
/// <c>[JsonConverter(typeof(FilterNodeJsonConverter))]</c> está no próprio tipo
/// <see cref="FilterNode"/>, então ela vale tanto para <c>QuerySpec&lt;T&gt;.Filter</c> quanto
/// para <c>RequestQuery.Filter</c> (e qualquer outro DTO que venha a expor uma propriedade
/// <see cref="FilterNode"/>), independentemente de qual ponto de entrada HTTP populou o DTO —
/// diferente de validar só em <c>QuerySpecModelBinder&lt;T&gt;.BuildSpec</c> ou
/// <c>RequestQueryExtensions.ToQuerySpec</c>, que não cobririam um <c>[FromBody] QuerySpec&lt;T&gt;</c>
/// desserializado diretamente pelo model binder de JSON do ASP.NET Core, sem passar por nenhum
/// dos dois.
/// <para>
/// <b>Quais limites valem aqui.</b> <see cref="JsonConverter{T}"/> não recebe
/// <see cref="IServiceProvider"/> do <c>System.Text.Json</c>, então a instância criada pelo
/// atributo <c>[JsonConverter]</c> de <see cref="FilterNode"/> (construtor sem argumentos) valida
/// contra <see cref="FilterLimits.Default"/>. Para que os limites configurados via
/// <c>AddQueryableDynamicFilter(Action&lt;FilterLimits&gt;)</c> cheguem à porta JSON, registre
/// uma instância construída com esses limites em <see cref="JsonSerializerOptions.Converters"/>
/// — o <c>System.Text.Json</c> dá precedência a um conversor registrado nas opções sobre o
/// atributo do tipo. O helper
/// <see cref="Queryable.DynamicFilter.Extensions.JsonSerializerOptionsExtensions.AddQueryableFilterLimits"/>
/// faz exatamente isso; o README mostra como ligá-lo às <c>JsonOptions</c> do MVC e da Minimal API.
/// </para>
/// </remarks>
public sealed class FilterNodeJsonConverter : JsonConverter<FilterNode>
{
    private readonly FilterLimits _limits;

    /// <summary>
    /// Construtor sem argumentos, exigido pelo <c>System.Text.Json</c> para instanciar o
    /// conversor a partir do atributo <c>[JsonConverter]</c> em <see cref="FilterNode"/>. Um
    /// construtor primário com parâmetro opcional <b>não</b> serve: em IL ele é um construtor de
    /// um parâmetro, e o <c>System.Text.Json</c> falha com "does not have a public parameterless
    /// constructor". Usa <see cref="FilterLimits.Default"/>.
    /// </summary>
    public FilterNodeJsonConverter() : this(null) { }

    /// <param name="limits">
    /// Tetos a aplicar em <see cref="Read"/>. Quando <c>null</c>, usa <see cref="FilterLimits.Default"/>.
    /// </param>
    public FilterNodeJsonConverter(FilterLimits? limits)
    {
        _limits = limits ?? FilterLimits.Default;
    }

    /// <summary>Tetos efetivamente aplicados por este conversor.</summary>
    public FilterLimits Limits => _limits;

    public override FilterNode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument document = JsonDocument.ParseValue(ref reader);
        FilterNode node = ReadNode(document.RootElement);

        FilterLimitValidator.Validate(node, _limits);

        return node;
    }

    public override void Write(Utf8JsonWriter writer, FilterNode value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(value);
        WriteNode(writer, value);
    }

    private static FilterNode ReadNode(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
            throw new JsonException(
                $"Nó de filtro inválido: esperado um objeto JSON, mas foi recebido '{element.ValueKind}'.");

        JsonElement? collectionElement = GetPropertyIgnoreCase(element, "collection");
        if (collectionElement is not null)
            return ReadQuantifier(element, collectionElement.Value);

        JsonElement? fieldElement = GetPropertyIgnoreCase(element, "field");
        if (fieldElement is not null)
            return ReadCondition(element, fieldElement.Value);

        JsonElement? logicElement = GetPropertyIgnoreCase(element, "logic");
        JsonElement? childrenElement = GetPropertyIgnoreCase(element, "children");
        if (logicElement is not null || childrenElement is not null)
            return ReadGroup(logicElement, childrenElement);

        JsonElement? notElement = GetPropertyIgnoreCase(element, "not");
        if (notElement is not null)
            return new FilterNot(ReadNode(notElement.Value));

        throw new JsonException(
            "Nó de filtro inválido: esperado 'field' (condição), 'logic' + 'children' (grupo), 'not' (negação) " +
            "ou 'collection' + 'any'/'all' (quantificador), " +
            "mas nenhum desses campos foi encontrado no objeto.");
    }

    /// <summary>
    /// <c>{ "collection": "produtos", "any": { ...nó... } }</c>, <c>{ "collection": "pedidos", "all": { ... } }</c>
    /// ou <c>{ "collection": "produtos", "any": null }</c> (coleção não vazia). Exatamente um de
    /// <c>any</c>/<c>all</c>; <c>all</c> exige nó.
    /// </summary>
    private static FilterQuantifier ReadQuantifier(JsonElement element, JsonElement collectionElement)
    {
        if (collectionElement.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(collectionElement.GetString()))
            throw new JsonException("Campo 'collection' de um quantificador precisa ser uma string não vazia.");

        string collection = collectionElement.GetString()!;
        bool hasAny = TryGetPropertyIgnoreCase(element, "any", out JsonElement anyElement);
        bool hasAll = TryGetPropertyIgnoreCase(element, "all", out JsonElement allElement);

        if (hasAny == hasAll)
            throw new JsonException(
                $"Quantificador sobre '{collection}' precisa de exatamente um campo: 'any' ou 'all'.");

        FilterQuantifierKind kind = hasAny ? FilterQuantifierKind.Any : FilterQuantifierKind.All;
        JsonElement innerElement = hasAny ? anyElement : allElement;

        if (innerElement.ValueKind == JsonValueKind.Null)
        {
            if (kind == FilterQuantifierKind.All)
                throw new JsonException($"Quantificador 'all' sobre '{collection}' exige uma condição (não pode ser null).");

            return new FilterQuantifier(collection, kind, null);
        }

        return new FilterQuantifier(collection, kind, ReadNode(innerElement));
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        JsonElement? found = GetPropertyIgnoreCase(element, name);
        value = found ?? default;
        return found is not null;
    }

    private static FilterCondition ReadCondition(JsonElement element, JsonElement fieldElement)
    {
        if (fieldElement.ValueKind != JsonValueKind.String)
            throw new JsonException("Campo 'field' de uma condição de filtro precisa ser uma string.");

        string field = fieldElement.GetString()
            ?? throw new JsonException("Campo 'field' de uma condição de filtro não pode ser nulo.");

        string op = "eq";
        JsonElement? operatorElement = GetPropertyIgnoreCase(element, "operator");
        if (operatorElement is { ValueKind: not JsonValueKind.Null } opElement)
        {
            string? rawOp = opElement.GetString();
            if (!string.IsNullOrWhiteSpace(rawOp))
                op = rawOp;
        }

        JsonElement? valueElement = GetPropertyIgnoreCase(element, "value");
        if (valueElement is null || valueElement.Value.ValueKind == JsonValueKind.Null)
            throw new JsonException(
                $"Condição de filtro para o campo '{field}' está sem o campo obrigatório 'value'.");

        string value = valueElement.Value.ValueKind == JsonValueKind.String
            ? valueElement.Value.GetString()!
            : valueElement.Value.GetRawText();

        return new FilterCondition(field, op, value);
    }

    private static FilterGroup ReadGroup(JsonElement? logicElement, JsonElement? childrenElement)
    {
        if (logicElement is null)
            throw new JsonException("Grupo de filtro está sem o campo obrigatório 'logic'.");

        if (childrenElement is null)
            throw new JsonException("Grupo de filtro está sem o campo obrigatório 'children'.");

        string? rawLogic = logicElement.Value.ValueKind == JsonValueKind.String
            ? logicElement.Value.GetString()
            : null;

        FilterLogic logic = rawLogic?.ToLowerInvariant() switch
        {
            "and" => FilterLogic.And,
            "or" => FilterLogic.Or,
            _ => throw new JsonException(
                $"Campo 'logic' inválido: '{rawLogic}'. Valores aceitos: 'and' ou 'or' (sem diferenciar maiúsculas/minúsculas).")
        };

        if (childrenElement.Value.ValueKind != JsonValueKind.Array)
            throw new JsonException("Campo 'children' de um grupo de filtro precisa ser um array.");

        List<FilterNode> children = childrenElement.Value
            .EnumerateArray()
            .Select(ReadNode)
            .ToList();

        return new FilterGroup(logic, children);
    }

    private static JsonElement? GetPropertyIgnoreCase(JsonElement element, string name)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }

        return null;
    }

    private static void WriteNode(Utf8JsonWriter writer, FilterNode node)
    {
        switch (node)
        {
            case FilterCondition condition:
                writer.WriteStartObject();
                writer.WriteString("field", condition.Field);
                writer.WriteString("operator", condition.Operator);
                writer.WriteString("value", condition.Value);
                writer.WriteEndObject();
                break;

            case FilterGroup group:
                writer.WriteStartObject();
                writer.WriteString("logic", group.Logic == FilterLogic.Or ? "or" : "and");
                writer.WritePropertyName("children");
                writer.WriteStartArray();
                foreach (FilterNode child in group.Children)
                    WriteNode(writer, child);
                writer.WriteEndArray();
                writer.WriteEndObject();
                break;

            case FilterNot not:
                writer.WriteStartObject();
                writer.WritePropertyName("not");
                WriteNode(writer, not.Inner);
                writer.WriteEndObject();
                break;

            case FilterQuantifier quantifier:
                writer.WriteStartObject();
                writer.WriteString("collection", quantifier.Collection);
                writer.WritePropertyName(quantifier.Kind == FilterQuantifierKind.All ? "all" : "any");
                if (quantifier.Inner is null)
                    writer.WriteNullValue();
                else
                    WriteNode(writer, quantifier.Inner);
                writer.WriteEndObject();
                break;

            default:
                throw new JsonException($"Tipo de nó '{node.GetType().Name}' não suportado para serialização.");
        }
    }
}
