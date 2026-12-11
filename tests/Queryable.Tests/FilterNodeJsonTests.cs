using System.Text.Json;
using Xunit;
using Queryable.DynamicFilter.Filtering;

namespace Queryable.Tests;

/// <summary>
/// Suíte da Etapa 4: <see cref="FilterNodeJsonConverter"/>, o conversor JSON polimórfico que
/// resolve o tipo concreto de <see cref="FilterNode"/> por presença de campo (sem discriminador
/// <c>$type</c>). O conversor é aplicado automaticamente via
/// <c>[JsonConverter(typeof(FilterNodeJsonConverter))]</c> em <see cref="FilterNode"/>, então os
/// testes usam <see cref="JsonSerializer"/> sem registrar nada em
/// <see cref="JsonSerializerOptions"/>.
/// </summary>
public class FilterNodeJsonTests
{
    [Fact]
    public void Deserializa_CondicaoFolhaSimples()
    {
        const string json = """{ "field": "nome", "operator": "eq", "value": "ana" }""";

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var condition = Assert.IsType<FilterCondition>(node);
        Assert.Equal("nome", condition.Field);
        Assert.Equal("eq", condition.Operator);
        Assert.Equal("ana", condition.Value);
    }

    [Fact]
    public void Deserializa_CondicaoSemOperator_AssumeEq()
    {
        const string json = """{ "field": "ativo", "value": "true" }""";

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var condition = Assert.IsType<FilterCondition>(node);
        Assert.Equal("eq", condition.Operator);
    }

    [Fact]
    public void Deserializa_CondicaoComOperatorVazio_AssumeEq()
    {
        const string json = """{ "field": "ativo", "operator": "", "value": "true" }""";

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var condition = Assert.IsType<FilterCondition>(node);
        Assert.Equal("eq", condition.Operator);
    }

    [Fact]
    public void Deserializa_GrupoOr_ComFilhos()
    {
        const string json = """
        {
            "logic": "or",
            "children": [
                { "field": "nome", "operator": "contains", "value": "ana" },
                { "field": "preco", "operator": "gte", "value": "100" }
            ]
        }
        """;

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var group = Assert.IsType<FilterGroup>(node);
        Assert.Equal(FilterLogic.Or, group.Logic);
        Assert.Equal(2, group.Children.Count);

        var first = Assert.IsType<FilterCondition>(group.Children[0]);
        Assert.Equal("nome", first.Field);
        Assert.Equal("contains", first.Operator);
        Assert.Equal("ana", first.Value);

        var second = Assert.IsType<FilterCondition>(group.Children[1]);
        Assert.Equal("preco", second.Field);
        Assert.Equal("gte", second.Operator);
        Assert.Equal("100", second.Value);
    }

    [Fact]
    public void Deserializa_GrupoAninhado_OrContendoAnd()
    {
        const string json = """
        {
          "logic": "or",
          "children": [
            { "field": "nome", "operator": "contains", "value": "ana" },
            {
              "logic": "and",
              "children": [
                { "field": "preco", "operator": "gte", "value": "100" },
                { "field": "ativo", "value": "true" }
              ]
            }
          ]
        }
        """;

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var group = Assert.IsType<FilterGroup>(node);
        Assert.Equal(FilterLogic.Or, group.Logic);
        Assert.Equal(2, group.Children.Count);

        Assert.IsType<FilterCondition>(group.Children[0]);
        var inner = Assert.IsType<FilterGroup>(group.Children[1]);
        Assert.Equal(FilterLogic.And, inner.Logic);
        Assert.Equal(2, inner.Children.Count);
    }

    [Fact]
    public void Deserializa_Not()
    {
        const string json = """{ "not": { "field": "ativo", "value": "true" } }""";

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var not = Assert.IsType<FilterNot>(node);
        var inner = Assert.IsType<FilterCondition>(not.Inner);
        Assert.Equal("ativo", inner.Field);
        Assert.Equal("true", inner.Value);
    }

    [Fact]
    public void Deserializa_LogicEmMaiusculas_Funciona()
    {
        const string json = """
        { "logic": "OR", "children": [ { "field": "nome", "value": "ana" } ] }
        """;

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var group = Assert.IsType<FilterGroup>(node);
        Assert.Equal(FilterLogic.Or, group.Logic);
    }

    [Fact]
    public void Deserializa_NomesDePropriedade_CaseInsensitive()
    {
        const string json = """{ "FIELD": "nome", "Operator": "EQ", "VaLuE": "ana" }""";

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var condition = Assert.IsType<FilterCondition>(node);
        Assert.Equal("nome", condition.Field);
        Assert.Equal("EQ", condition.Operator);
        Assert.Equal("ana", condition.Value);
    }

    [Fact]
    public void Deserializa_GrupoComNomesMaiusculos_Funciona()
    {
        const string json = """
        { "LOGIC": "and", "CHILDREN": [ { "field": "nome", "value": "ana" } ] }
        """;

        FilterNode node = JsonSerializer.Deserialize<FilterNode>(json)!;

        var group = Assert.IsType<FilterGroup>(node);
        Assert.Equal(FilterLogic.And, group.Logic);
        Assert.Single(group.Children);
    }

    [Fact]
    public void Deserializa_ObjetoSemFieldLogicChildrenOuNot_LancaJsonExceptionComMensagemClara()
    {
        const string json = """{ "foo": "bar" }""";

        JsonException ex = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FilterNode>(json));

        Assert.Contains("field", ex.Message);
        Assert.Contains("logic", ex.Message);
        Assert.Contains("not", ex.Message);
    }

    [Fact]
    public void Deserializa_CondicaoSemValue_LancaJsonExceptionComMensagemClara()
    {
        const string json = """{ "field": "nome", "operator": "eq" }""";

        JsonException ex = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FilterNode>(json));

        Assert.Contains("nome", ex.Message);
        Assert.Contains("value", ex.Message);
    }

    [Fact]
    public void Deserializa_GrupoSemChildren_LancaJsonException()
    {
        const string json = """{ "logic": "and" }""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FilterNode>(json));
    }

    [Fact]
    public void Deserializa_LogicInvalido_LancaJsonException()
    {
        const string json = """{ "logic": "xor", "children": [] }""";

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FilterNode>(json));
    }

    [Fact]
    public void RoundTrip_CondicaoSimples_DesserializaDeVoltaParaArvoreEquivalente()
    {
        var original = new FilterCondition("nome", "eq", "ana");

        string json = JsonSerializer.Serialize<FilterNode>(original);
        FilterNode roundTripped = JsonSerializer.Deserialize<FilterNode>(json)!;

        Assert.Equal(original, roundTripped);
    }

    [Fact]
    public void RoundTrip_ArvoreComposta_DesserializaDeVoltaParaArvoreEquivalente()
    {
        FilterNode original = new FilterGroup(FilterLogic.Or,
        [
            new FilterCondition("nome", "contains", "ana"),
            new FilterNot(new FilterCondition("ativo", "eq", "false")),
            new FilterGroup(FilterLogic.And,
            [
                new FilterCondition("preco", "gte", "100"),
                new FilterCondition("ativo", "eq", "true")
            ])
        ]);

        string json = JsonSerializer.Serialize(original);
        FilterNode roundTripped = JsonSerializer.Deserialize<FilterNode>(json)!;

        // Desde a Etapa 8 (issue #1), FilterGroup compara Children por valor, elemento a
        // elemento — Assert.Equal é ao mesmo tempo a prova do round-trip e da igualdade
        // estrutural (o original é array literal, o round-trip produz List<T>).
        Assert.Equal(original, roundTripped);
    }

    [Fact]
    public void Serializa_Grupo_ProduzFormatoEsperado()
    {
        FilterNode filter = new FilterGroup(FilterLogic.Or,
        [
            new FilterCondition("nome", "contains", "ana")
        ]);

        string json = JsonSerializer.Serialize(filter);

        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        Assert.Equal("or", root.GetProperty("logic").GetString());
        Assert.Equal(JsonValueKind.Array, root.GetProperty("children").ValueKind);
        JsonElement child = root.GetProperty("children")[0];
        Assert.Equal("nome", child.GetProperty("field").GetString());
        Assert.Equal("contains", child.GetProperty("operator").GetString());
        Assert.Equal("ana", child.GetProperty("value").GetString());
    }
}
