using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Queryable.Sample.Tests;

/// <summary>
/// Testes de ponta a ponta pela borda HTTP do projeto de exemplo: o que só um teste com servidor real
/// prova — binding de <c>QuerySpec&lt;T&gt;</c> no MVC e no Minimal API, e que erro de entrada do
/// cliente vira 400, não 500.
/// </summary>
public class HttpEndToEndTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    public static TheoryData<string> Rotas => new() { "/api/produtos", "/min/produtos" };

    private async Task<JsonElement> GetJson(string url)
    {
        HttpResponseMessage response = await _client.GetAsync(url, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }

    private static string[] Nomes(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("nome").GetString()!).ToArray();

    [Theory]
    [MemberData(nameof(Rotas))]
    public async Task Filtro_Ordenacao_EPaginacao(string rota)
    {
        JsonElement page = await GetJson($"{rota}?ativo=true&sort=-preco&pageSize=2");

        Assert.Equal(["Notebook", "Teclado"], Nomes(page));
        Assert.Equal(3, page.GetProperty("meta").GetProperty("totalCount").GetInt32());
        Assert.True(page.GetProperty("meta").GetProperty("hasNext").GetBoolean());
    }

    [Theory]
    [MemberData(nameof(Rotas))]
    public async Task SemSort_UsaADefaultSortDaConfiguracao(string rota)
    {
        JsonElement page = await GetJson(rota);

        Assert.Equal(["Notebook", "Monitor", "Teclado", "Mouse"], Nomes(page));
    }

    [Theory]
    [MemberData(nameof(Rotas))]
    public async Task MiniLinguagem_E_OperadoresNovos(string rota)
    {
        JsonElement page = await GetJson($"{rota}?filter=" + Uri.EscapeDataString("nome__istartswith=\"m\" or id__nin=(1,2,3)"));

        Assert.Equal(["Notebook", "Monitor", "Mouse"], Nomes(page));
    }

    [Theory]
    [InlineData("/api/produtos?senhainterna=x", "field_not_filterable")]
    [InlineData("/api/produtos?preco=abc", "invalid_value")]
    [InlineData("/api/produtos?sort=inexistente", "field_not_sortable")]
    [InlineData("/min/produtos?preco=abc", "invalid_value")]
    [InlineData("/min/produtos?page=2147483647&pageSize=100", "page_out_of_range")]
    [InlineData("/min/produtos?filter=nome%3D(", "filter_syntax")]
    [InlineData("/min/produtos?pageSize=101", "limit_exceeded")]
    [InlineData("/min/produtos?categoria.nome=Perifericos", "field_not_filterable")]
    public async Task ErroDeEntrada_Vira400_ComErrorCode(string url, string errorCode)
    {
        HttpResponseMessage response = await _client.GetAsync(url, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal(errorCode, problem.GetProperty("errorCode").GetString());
    }

    [Theory]
    [InlineData("/api/produtos?filter=nome%3D(")]
    [InlineData("/min/produtos?filter=nome%3D(")]
    [InlineData("/api/produtos?pageSize=101")]
    [InlineData("/min/produtos?pageSize=101")]
    public async Task ErroDeBinding_SintaxeOuLimite_Vira400(string url)
    {
        HttpResponseMessage response = await _client.GetAsync(url, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Cursor_PercorreTodasAsPaginasNaOrdemPadrao()
    {
        var nomes = new List<string>();
        string? after = null;
        do
        {
            string url = "/min/produtos/cursor?pageSize=3" + (after is null ? "" : "&after=" + Uri.EscapeDataString(after));
            JsonElement page = await GetJson(url);
            nomes.AddRange(Nomes(page));
            after = page.GetProperty("nextCursor").GetString();
        } while (after is not null);

        Assert.Equal(["Notebook", "Monitor", "Teclado", "Mouse"], nomes);
    }

    [Fact]
    public async Task Cursor_Invalido_400ComCodigo()
    {
        HttpResponseMessage response = await _client.GetAsync("/min/produtos/cursor?after=lixo", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        Assert.Equal("invalid_value", body.GetProperty("errorCode").GetString());
    }
}
