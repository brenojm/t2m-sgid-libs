using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;

namespace T2M.SGId.Authentication.Tests;

public class AuthenticationTests
{
    private static readonly string[] Admin = [TestApi.AdminRole];

    [Fact]
    public async Task Sem_token_responde_401_em_json()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(401, body.GetProperty("status").GetInt32());
        Assert.Equal("Acesso não autorizado", body.GetProperty("titulo").GetString());
        Assert.Equal("GET /me", body.GetProperty("instancia").GetString());
    }

    [Fact]
    public async Task Token_valido_projeta_identidade_e_roles()
    {
        await using var api = await TestApi.StartAsync();

        var me = await (await api.GetAsync("/me", TestTokens.User(["TESTE_ADMIN", "TESTE_GESTOR"])))
            .Content.ReadFromJsonAsync<MeResponse>();

        Assert.NotNull(me);
        Assert.Equal("Colaborador de Teste", me.Name);
        Assert.Equal("colaborador@t2mlab.com", me.Email);
        Assert.Equal("colaborador@t2mlab.com", me.ClaimTypesEmail);
        Assert.Equal("0088-000129", me.Matricula);
        Assert.Equal("42", me.UsuarioId);
        Assert.Equal(["TESTE_ADMIN", "TESTE_GESTOR"], me.Roles);
        Assert.False(me.IsClient);
    }

    [Fact]
    public async Task Role_exigida_presente_libera_o_acesso()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", TestTokens.User(Admin));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Sem_a_role_exigida_responde_403_em_json()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", TestTokens.User(["TESTE_COLABORADOR"]));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(403, body.GetProperty("status").GetInt32());
        Assert.Equal("Acesso proibido", body.GetProperty("titulo").GetString());
    }

    [Fact]
    public async Task Role_de_outro_sistema_nao_vale()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", TestTokens.User(Admin, TestTokens.OtherSystemId));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task So_as_roles_do_proprio_sistema_sao_projetadas()
    {
        await using var api = await TestApi.StartAsync();

        var token = TestTokens.UserInSystems(
            (TestTokens.OtherSystemId, ["OUTRO_ADMIN"]),
            (TestTokens.SystemId, ["TESTE_GESTOR"]));

        var me = await (await api.GetAsync("/me", token)).Content.ReadFromJsonAsync<MeResponse>();

        Assert.Equal(["TESTE_GESTOR"], me!.Roles);
    }

    [Fact]
    public async Task Token_de_sistema_e_reconhecido()
    {
        await using var api = await TestApi.StartAsync();

        var me = await (await api.GetAsync("/me", TestTokens.Client(["TESTE_SYS_READ"])))
            .Content.ReadFromJsonAsync<MeResponse>();

        Assert.True(me!.IsClient);
        Assert.Null(me.Email);
        Assert.Equal(["TESTE_SYS_READ"], me.Roles);
    }

    [Fact]
    public async Task Assinatura_de_chave_desconhecida_e_recusada()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", TestTokens.SignedByForeignKey(Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_sem_assinatura_e_recusado()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", TestTokens.Unsigned(Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_hmac_assinado_com_a_chave_publica_e_recusado()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", TestTokens.SignedWithHmac(Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_vencido_e_recusado()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", TestTokens.User(Admin, expiresAtUtc: DateTime.UtcNow.AddMinutes(-1)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_vencido_dentro_da_tolerancia_e_aceito()
    {
        var settings = TestApi.DefaultSettings();
        settings["SGId:ClockSkewSeconds"] = "120";
        await using var api = await TestApi.StartAsync(settings);

        var response = await api.GetAsync("/admin", TestTokens.User(Admin, expiresAtUtc: DateTime.UtcNow.AddSeconds(-30)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Falha_de_validacao_registra_so_a_categoria()
    {
        await using var api = await TestApi.StartAsync();
        var token = TestTokens.SignedByForeignKey(Admin);

        await api.GetAsync("/admin", token);

        var log = Assert.Single(api.Logs.Messages, m => m.StartsWith("Falha na validação do token SGId"));
        Assert.DoesNotContain(token, log);
        Assert.DoesNotContain(token.Split('.')[2], log);
    }

    [Fact]
    public async Task Cookie_e_ignorado_por_padrao()
    {
        await using var api = await TestApi.StartAsync();

        var response = await api.GetAsync("/admin", cookie: TestTokens.User(Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Cookie_e_aceito_quando_habilitado()
    {
        await using var api = await TestApi.StartAsync(configure: options => options.AcceptSessionCookie = true);

        var response = await api.GetAsync("/admin", cookie: TestTokens.User(Admin));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Header_prevalece_sobre_o_cookie()
    {
        await using var api = await TestApi.StartAsync(configure: options => options.AcceptSessionCookie = true);

        var me = await (await api.GetAsync(
                "/me",
                bearer: TestTokens.User(["DO_HEADER"]),
                cookie: TestTokens.User(["DO_COOKIE"])))
            .Content.ReadFromJsonAsync<MeResponse>();

        Assert.Equal(["DO_HEADER"], me!.Roles);
    }

    [Fact]
    public async Task Header_invalido_nao_cai_para_o_cookie()
    {
        await using var api = await TestApi.StartAsync(configure: options => options.AcceptSessionCookie = true);

        var response = await api.GetAsync(
            "/admin",
            bearer: TestTokens.SignedByForeignKey(Admin),
            cookie: TestTokens.User(Admin));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task OnUserResolved_acrescenta_claims_da_aplicacao()
    {
        await using var api = await TestApi.StartAsync(configure: options =>
            options.OnUserResolved = (context, identity) =>
            {
                identity.AddClaim(new Claim("extra", "id-" + context.Principal!.GetSGIdUsuarioId()));
                return Task.CompletedTask;
            });

        var me = await (await api.GetAsync("/me", TestTokens.User(Admin))).Content.ReadFromJsonAsync<MeResponse>();

        Assert.Equal("id-42", me!.Extra);
    }

    [Fact]
    public async Task Chaves_antigas_funcionam_e_geram_aviso()
    {
        await using var api = await TestApi.StartAsync(new Dictionary<string, string?>
        {
            ["JwtSettings:SystemId"] = TestTokens.SystemId,
            ["JwtSettings:PublicKey"] = TestTokens.PublicKeyBase64,
        });

        var response = await api.GetAsync("/admin", TestTokens.User(Admin));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(api.Logs.Messages, m => m.Contains("'JwtSettings:SystemId' está obsoleta"));
        Assert.Contains(api.Logs.Messages, m => m.Contains("'JwtSettings:PublicKey' está obsoleta"));
    }
}
