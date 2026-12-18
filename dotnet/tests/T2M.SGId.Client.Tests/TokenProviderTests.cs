using System.Net;

namespace T2M.SGId.Client.Tests;

public class TokenProviderTests
{
    [Fact]
    public async Task Pede_o_token_por_client_credentials_em_form_urlencoded()
    {
        using var harness = Harness.Create();

        var token = await harness.Tokens.GetTokenAsync();

        Assert.Equal("token-1", token);

        var request = Assert.Single(harness.Backend.TokenRequests);
        Assert.Equal("POST", request.Method);
        Assert.Equal(FakeBackend.TokenUrl, request.Url);
        Assert.Contains("grant_type=client_credentials", request.Body);
        Assert.Contains($"client_id={Harness.ClientId}", request.Body);
        Assert.Contains($"client_secret={Harness.ClientSecret}", request.Body);
    }

    [Fact]
    public async Task Reutiliza_o_token_enquanto_vale()
    {
        using var harness = Harness.Create();

        var first = await harness.Tokens.GetTokenAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(58));
        var second = await harness.Tokens.GetTokenAsync();

        Assert.Equal(first, second);
        Assert.Single(harness.Backend.TokenRequests);
    }

    [Fact]
    public async Task Renova_um_minuto_antes_de_vencer()
    {
        using var harness = Harness.Create();

        await harness.Tokens.GetTokenAsync();
        harness.Clock.Advance(TimeSpan.FromMinutes(59));
        var renewed = await harness.Tokens.GetTokenAsync();

        Assert.Equal("token-2", renewed);
        Assert.Equal(2, harness.Backend.TokenRequests.Count);
    }

    [Fact]
    public async Task Token_de_validade_curta_nao_fica_em_cache()
    {
        using var harness = Harness.Create();
        harness.Backend.ExpiresIn = 30;

        await harness.Tokens.GetTokenAsync();
        await harness.Tokens.GetTokenAsync();

        Assert.Equal(2, harness.Backend.TokenRequests.Count);
    }

    [Fact]
    public async Task Chamadas_simultaneas_emitem_um_token_so()
    {
        using var harness = Harness.Create();
        harness.Backend.TokenDelay = TimeSpan.FromMilliseconds(150);

        var tokens = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => harness.Tokens.GetTokenAsync()));

        Assert.All(tokens, token => Assert.Equal("token-1", token));
        Assert.Single(harness.Backend.TokenRequests);
    }

    [Fact]
    public async Task Invalidate_descarta_o_token_atual()
    {
        using var harness = Harness.Create();

        var first = await harness.Tokens.GetTokenAsync();
        harness.Tokens.Invalidate(first);

        Assert.Equal("token-2", await harness.Tokens.GetTokenAsync());
    }

    [Fact]
    public async Task Invalidate_de_um_token_antigo_nao_afeta_o_atual()
    {
        using var harness = Harness.Create();

        await harness.Tokens.GetTokenAsync();
        harness.Tokens.Invalidate("token-de-outra-epoca");
        await harness.Tokens.GetTokenAsync();

        Assert.Single(harness.Backend.TokenRequests);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task Credencial_recusada_vira_InvalidCredentials_sem_vazar_o_secret(HttpStatusCode status)
    {
        using var harness = Harness.Create();
        harness.Backend.TokenResponse = () => FakeBackend.Json("""{"error":"invalid_client"}""", status);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.Tokens.GetTokenAsync());

        Assert.Equal(SGIdIntegrationFailure.InvalidCredentials, exception.Failure);
        Assert.Equal(status, exception.StatusCode);
        Assert.Contains("SGId:ClientSecret", exception.Message);
        Assert.DoesNotContain(Harness.ClientSecret, exception.ToString());
    }

    [Fact]
    public async Task Erro_do_servidor_vira_Unavailable()
    {
        using var harness = Harness.Create();
        harness.Backend.TokenResponse = () => FakeBackend.Status(HttpStatusCode.BadGateway);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.Tokens.GetTokenAsync());

        Assert.Equal(SGIdIntegrationFailure.Unavailable, exception.Failure);
    }

    [Fact]
    public async Task Falha_de_rede_vira_Unavailable()
    {
        using var harness = Harness.Create();
        harness.Backend.TokenResponse = () => throw new HttpRequestException("conexão recusada");

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.Tokens.GetTokenAsync());

        Assert.Equal(SGIdIntegrationFailure.Unavailable, exception.Failure);
        Assert.Equal(FakeBackend.TokenUrl, exception.Url);
    }

    [Theory]
    [InlineData("""{"token_type":"Bearer","expires_in":3600}""")]
    [InlineData("""{"access_token":"","expires_in":3600}""")]
    [InlineData("isto não é json")]
    public async Task Resposta_sem_token_vira_UnexpectedResponse(string body)
    {
        using var harness = Harness.Create();
        harness.Backend.TokenResponse = () => FakeBackend.Json(body);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.Tokens.GetTokenAsync());

        Assert.Equal(SGIdIntegrationFailure.UnexpectedResponse, exception.Failure);
    }

    [Fact]
    public async Task Falha_nao_fica_em_cache()
    {
        using var harness = Harness.Create();
        harness.Backend.TokenResponse = () => FakeBackend.Status(HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.Tokens.GetTokenAsync());

        harness.Backend.TokenResponse = null;

        Assert.Equal("token-1", await harness.Tokens.GetTokenAsync());
    }

    [Fact]
    public async Task Cancelamento_do_chamador_nao_vira_erro_de_integracao()
    {
        using var harness = Harness.Create();
        harness.Backend.TokenDelay = TimeSpan.FromSeconds(5);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => harness.Tokens.GetTokenAsync(cancellation.Token));
    }
}
