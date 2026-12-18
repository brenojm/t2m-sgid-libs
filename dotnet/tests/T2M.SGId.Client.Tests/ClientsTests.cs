using System.Net;
using Microsoft.Extensions.DependencyInjection;
using T2M.SGId.Authentication;

namespace T2M.SGId.Client.Tests;

public class DataCoreClientTests
{
    private const string Usuarios = FakeBackend.DataCoreUrl + "/api/v1/integracoes/usuarios";

    [Fact]
    public async Task Lista_usuarios_com_o_token_de_sistema()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json(
            """[{"nome":"Ana Souza","email":"ana@t2mlab.com","matricula":"0088-000129"},{"nome":"Sem Dados","email":null,"matricula":null}]""");

        var usuarios = await harness.DataCore.GetUsuariosAsync();

        Assert.Equal(2, usuarios.Count);
        Assert.Equal(new DataCoreUsuario { Nome = "Ana Souza", Email = "ana@t2mlab.com", Matricula = "0088-000129" }, usuarios[0]);
        Assert.Null(usuarios[1].Email);

        var request = Assert.Single(harness.Backend.ApiRequests);
        Assert.Equal("GET", request.Method);
        Assert.Equal(Usuarios, request.Url);
        Assert.Equal("Bearer token-1", request.Authorization);
    }

    [Fact]
    public async Task Lista_de_usuarios_fica_em_cache()
    {
        using var harness = Harness.Create();

        await harness.DataCore.GetUsuariosAsync();
        await harness.DataCore.GetUsuariosAsync();

        Assert.Single(harness.Backend.ApiRequests);
    }

    [Fact]
    public async Task Cache_zero_consulta_sempre()
    {
        var settings = Harness.DefaultSettings();
        settings["DataCore:CacheMinutes"] = "0";
        using var harness = Harness.Create(settings);

        await harness.DataCore.GetUsuariosAsync();
        await harness.DataCore.GetUsuariosAsync();

        Assert.Equal(2, harness.Backend.ApiRequests.Count);
    }

    [Fact]
    public async Task Falha_nao_fica_em_cache()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Status(HttpStatusCode.ServiceUnavailable);

        await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetUsuariosAsync());

        harness.Backend.Api = _ => FakeBackend.Json("""[{"nome":"Ana"}]""");

        Assert.Single(await harness.DataCore.GetUsuariosAsync());
    }

    [Fact]
    public async Task Le_clientes_contratos_e_gestores()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json(
            """
            [
              {"nome":"Cliente A","contratos":[
                {"nome":"Contrato 1","descricao":"Suporte","dataInicio":"2026-01-15T00:00:00","dataFim":null,
                 "gestores":[{"nome":"Bia Lima","email":"bia@t2mlab.com"}]}]},
              {"nome":"Cliente sem contratos"}
            ]
            """);

        var clientes = await harness.DataCore.GetClientesAsync();

        Assert.Equal(FakeBackend.DataCoreUrl + "/api/v1/integracoes/clientes", harness.Backend.ApiRequests[0].Url);

        var contrato = Assert.Single(clientes[0].Contratos);
        Assert.Equal("Contrato 1", contrato.Nome);
        Assert.Equal(new DateTime(2026, 1, 15), contrato.DataInicio);
        Assert.Null(contrato.DataFim);
        Assert.Equal("bia@t2mlab.com", Assert.Single(contrato.Gestores).Email);

        // Lista ausente no JSON chega vazia, nunca nula.
        Assert.Empty(clientes[1].Contratos);
    }

    [Fact]
    public async Task Le_cargos_e_niveis()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json(
            """[{"nome":"Analista","niveis":[{"descricao":"Júnior"},{"descricao":"Pleno"}]}]""");

        var cargo = Assert.Single(await harness.DataCore.GetCargosAsync());

        Assert.Equal(FakeBackend.DataCoreUrl + "/api/v1/integracoes/cargos", harness.Backend.ApiRequests[0].Url);
        Assert.Equal(["Júnior", "Pleno"], cargo.Niveis.Select(n => n.Descricao));
    }

    [Fact]
    public async Task Le_cargos_dos_usuarios()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json(
            """[{"email":"ana@t2mlab.com","cargo":"Analista","nivel":"Pleno"},{"email":"semcargo@t2mlab.com","cargo":null,"nivel":null}]""");

        var cargos = await harness.DataCore.GetUsuariosCargosAsync();

        Assert.Equal(Usuarios + "/cargos", harness.Backend.ApiRequests[0].Url);
        Assert.Equal("Pleno", cargos[0].Nivel);
        Assert.Null(cargos[1].Cargo);
    }

    [Fact]
    public async Task Cargo_por_email_escapa_o_parametro()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json("""{"email":"ana+teste@t2mlab.com","cargo":"Analista","nivel":"Pleno"}""");

        var cargo = await harness.DataCore.GetCargoPorEmailAsync(" ana+teste@t2mlab.com ");

        Assert.Equal("Analista", cargo!.Cargo);
        Assert.Equal(
            Usuarios + "/cargos/por-email?email=ana%2Bteste%40t2mlab.com",
            harness.Backend.ApiRequests[0].Url);
    }

    [Fact]
    public async Task Cargo_por_email_inexistente_devolve_null()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Status(HttpStatusCode.NotFound);

        Assert.Null(await harness.DataCore.GetCargoPorEmailAsync("ninguem@t2mlab.com"));
    }

    [Fact]
    public async Task Lista_com_404_e_erro_e_nao_lista_vazia()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Status(HttpStatusCode.NotFound);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetClientesAsync());

        Assert.Equal(SGIdIntegrationFailure.UnexpectedResponse, exception.Failure);
    }

    [Fact]
    public async Task Acesso_negado_explica_a_role_e_a_url()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Status(HttpStatusCode.Forbidden);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetClientesAsync());

        Assert.Equal(SGIdIntegrationFailure.Forbidden, exception.Failure);
        Assert.Equal(HttpStatusCode.Forbidden, exception.StatusCode);
        Assert.Contains("DATACORE_SYS_CLIENTES_READ", exception.Message);
        Assert.Contains(FakeBackend.DataCoreUrl + "/api/v1/integracoes/clientes", exception.Message);

        // 403 não é problema de token: não adianta emitir outro.
        Assert.Single(harness.Backend.TokenRequests);
        Assert.Single(harness.Backend.ApiRequests);
    }

    [Fact]
    public async Task Token_rejeitado_e_renovado_e_a_chamada_repetida_uma_vez()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = request => request.Authorization == "Bearer token-1"
            ? FakeBackend.Status(HttpStatusCode.Unauthorized)
            : FakeBackend.Json("""[{"nome":"Ana"}]""");

        var usuarios = await harness.DataCore.GetUsuariosAsync();

        Assert.Single(usuarios);
        Assert.Equal(["Bearer token-1", "Bearer token-2"], harness.Backend.ApiRequests.Select(r => r.Authorization));
        Assert.Equal("token-2", await harness.Tokens.GetTokenAsync());
    }

    [Fact]
    public async Task Token_rejeitado_duas_vezes_vira_Unauthorized()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Status(HttpStatusCode.Unauthorized);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetUsuariosAsync());

        Assert.Equal(SGIdIntegrationFailure.Unauthorized, exception.Failure);
        Assert.Equal(2, harness.Backend.ApiRequests.Count);
        Assert.Equal(2, harness.Backend.TokenRequests.Count);
    }

    [Fact]
    public async Task Erro_do_servidor_vira_Unavailable()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Status(HttpStatusCode.InternalServerError);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetCargosAsync());

        Assert.Equal(SGIdIntegrationFailure.Unavailable, exception.Failure);
    }

    [Fact]
    public async Task Falha_de_rede_vira_Unavailable()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => throw new HttpRequestException("sem rota");

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetCargosAsync());

        Assert.Equal(SGIdIntegrationFailure.Unavailable, exception.Failure);
    }

    [Theory]
    [InlineData("<html>manutenção</html>")]
    [InlineData("null")]
    [InlineData("""{"items":[]}""")]
    public async Task Corpo_fora_do_formato_vira_UnexpectedResponse(string body)
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json(body);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetCargosAsync());

        Assert.Equal(SGIdIntegrationFailure.UnexpectedResponse, exception.Failure);
    }

    [Fact]
    public async Task Falha_ao_emitir_o_token_chega_ao_chamador()
    {
        using var harness = Harness.Create();
        harness.Backend.TokenResponse = () => FakeBackend.Status(HttpStatusCode.Unauthorized);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(() => harness.DataCore.GetUsuariosAsync());

        Assert.Equal(SGIdIntegrationFailure.InvalidCredentials, exception.Failure);
        Assert.Empty(harness.Backend.ApiRequests);
    }
}

public class SGIdDirectoryClientTests
{
    [Fact]
    public async Task Lista_os_emails_de_uma_role()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json("""["ana@t2mlab.com","bia@t2mlab.com"]""");

        var emails = await harness.Directory.GetEmailsPorRoleAsync("SGP_GESTOR");

        Assert.Equal(["ana@t2mlab.com", "bia@t2mlab.com"], emails);

        var request = Assert.Single(harness.Backend.ApiRequests);
        Assert.Equal(FakeBackend.SGIdUrl + "/api/v1/integracoes/usuarios?role=SGP_GESTOR", request.Url);
        Assert.Equal("Bearer token-1", request.Authorization);
    }

    [Fact]
    public async Task Role_nao_liberada_devolve_null()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Json("""{"titulo":"Role não disponível"}""", HttpStatusCode.NotFound);

        Assert.Null(await harness.Directory.GetEmailsPorRoleAsync("SGP_SECRETA"));
    }

    [Fact]
    public async Task Acesso_negado_cita_a_role_do_sgid()
    {
        using var harness = Harness.Create();
        harness.Backend.Api = _ => FakeBackend.Status(HttpStatusCode.Forbidden);

        var exception = await Assert.ThrowsAsync<SGIdIntegrationException>(
            () => harness.Directory.GetEmailsPorRoleAsync("SGP_GESTOR"));

        Assert.Contains("SGID_SYS_USUARIOS_READ", exception.Message);
    }
}

public class ClientConfigurationTests
{
    private static InvalidOperationException Fails(Dictionary<string, string?> settings, bool withDataCore = false) =>
        Assert.Throws<InvalidOperationException>(() =>
        {
            var builder = new ServiceCollection().AddSGIdClient(Harness.Config(settings));

            if (withDataCore)
                builder.AddDataCoreClient();
        });

    [Theory]
    [InlineData("SGId:ClientId")]
    [InlineData("SGId:ClientSecret")]
    [InlineData("SGId:ApiBaseUrl")]
    public void Chave_obrigatoria_ausente_impede_a_subida(string key)
    {
        var settings = Harness.DefaultSettings();
        settings.Remove(key);

        Assert.Contains($"'{key}'", Fails(settings).Message);
    }

    [Fact]
    public void Nao_exige_a_chave_publica()
    {
        // Um serviço que só consome integrações não valida tokens.
        new ServiceCollection().AddSGIdClient(Harness.Config(Harness.DefaultSettings()));
    }

    [Theory]
    [InlineData("apis.exemplo.test/api.sgid-dev")]
    [InlineData("ftp://apis.exemplo.test")]
    public void Url_da_api_precisa_ser_http_completa(string url)
    {
        var settings = Harness.DefaultSettings();
        settings["SGId:ApiBaseUrl"] = url;

        Assert.Contains("'SGId:ApiBaseUrl'", Fails(settings).Message);
    }

    [Fact]
    public void DataCore_sem_BaseUrl_impede_a_subida()
    {
        var settings = Harness.DefaultSettings();
        settings.Remove("DataCore:BaseUrl");

        Assert.Contains("'DataCore:BaseUrl'", Fails(settings, withDataCore: true).Message);
    }

    [Fact]
    public void Cache_negativo_e_recusado()
    {
        var settings = Harness.DefaultSettings();
        settings["DataCore:CacheMinutes"] = "-5";

        Assert.Contains("CacheMinutes", Fails(settings, withDataCore: true).Message);
    }

    [Fact]
    public async Task Barra_no_fim_das_urls_e_tolerada()
    {
        var settings = Harness.DefaultSettings();
        settings["SGId:ApiBaseUrl"] = FakeBackend.SGIdUrl + "/";
        settings["DataCore:BaseUrl"] = FakeBackend.DataCoreUrl + "/";
        using var harness = Harness.Create(settings);

        await harness.DataCore.GetCargosAsync();

        Assert.Equal(FakeBackend.TokenUrl, harness.Backend.TokenRequests[0].Url);
        Assert.Equal(FakeBackend.DataCoreUrl + "/api/v1/integracoes/cargos", harness.Backend.ApiRequests[0].Url);
    }

    [Theory]
    [InlineData("DataCore:TokenUrl", FakeBackend.SGIdUrl + "/api/token")]
    [InlineData("SGId:TokenExchangeUrl", FakeBackend.SGIdUrl + "/api/Colaborador/login/getToken")]
    public async Task Chaves_antigas_do_sga_e_da_intranet_continuam_funcionando(string urlKey, string urlValue)
    {
        var settings = new Dictionary<string, string?>
        {
            ["JwtSettings:SystemId"] = Harness.ClientId,
            ["DataCore:ClientSecret"] = Harness.ClientSecret,
            [urlKey] = urlValue,
            ["DataCore:BaseUrl"] = FakeBackend.DataCoreUrl,
        };

        var result = SGIdConfiguration.Read(Harness.Config(settings), SGIdRequirements.ClientCredentials);

        Assert.Equal(FakeBackend.SGIdUrl, result.Options.ApiBaseUrl);
        Assert.Equal(3, result.Warnings.Count);
        Assert.Contains(result.Warnings, w => w.Contains($"'{urlKey}'"));
        Assert.Contains(result.Warnings, w => w.Contains("'DataCore:ClientSecret'"));

        using var harness = Harness.Create(settings);
        await harness.DataCore.GetCargosAsync();

        Assert.Contains($"client_secret={Harness.ClientSecret}", harness.Backend.TokenRequests[0].Body);
    }

    [Fact]
    public void Quem_so_valida_tokens_nao_recebe_aviso_sobre_chaves_de_integracao()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);

        var result = SGIdConfiguration.Read(Harness.Config(new Dictionary<string, string?>
        {
            ["SGId:ClientId"] = Harness.ClientId,
            ["SGId:PublicKey"] = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo()),
            ["DataCore:ClientSecret"] = Harness.ClientSecret,
            ["DataCore:TokenUrl"] = FakeBackend.TokenUrl,
        }));

        Assert.Empty(result.Warnings);
    }
}
