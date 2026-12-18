using Microsoft.AspNetCore.Mvc;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using T2M.SGId.Authentication;

namespace T2M.SGId.Login.Tests;

public class LoginFlowTests
{
    private static async Task<JsonElement> BodyAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Login_redireciona_para_o_sgid_com_state_guardado_em_cookie()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.GetAsync("/api/auth/login");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var location = response.Headers.Location!;
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.StartsWith(FakeSGId.LoginUrl, location.AbsoluteUri);
        Assert.Equal(Tokens.SystemId, query["client_id"]);
        Assert.Equal("code", query["response_type"]);

        var state = app.Cookies[TestApp.StateCookie];
        Assert.Equal(state.Value, query["state"]);
        Assert.Equal(64, state.Value.Length);
        Assert.True(state.Has("httponly"));
        Assert.True(state.Has("secure"));
        Assert.Equal("lax", state.Attribute("samesite"));
        Assert.Null(state.Attribute("domain"));
        Assert.InRange(state.Expires!.Value, DateTimeOffset.UtcNow.AddMinutes(9), DateTimeOffset.UtcNow.AddMinutes(11));
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Cada_login_gera_um_state_diferente()
    {
        await using var app = await TestApp.StartAsync();

        await app.GetAsync("/api/auth/login");
        var first = app.Cookies[TestApp.StateCookie].Value;
        await app.GetAsync("/api/auth/login");

        Assert.NotEqual(first, app.Cookies[TestApp.StateCookie].Value);
    }

    [Fact]
    public async Task Login_preserva_a_query_ja_existente_na_url_do_sgid()
    {
        var settings = TestApp.DefaultSettings();
        settings["SGId:LoginUrl"] = "https://sgid.exemplo.test/entrar?tema=escuro";
        await using var app = await TestApp.StartAsync(settings);

        var location = (await app.GetAsync("/api/auth/login")).Headers.Location!;
        var query = QueryHelpers.ParseQuery(location.Query);

        Assert.Equal("/entrar", location.AbsolutePath);
        Assert.Equal("escuro", query["tema"]);
        Assert.Equal(Tokens.SystemId, query["client_id"]);
    }

    [Fact]
    public async Task Callback_troca_o_codigo_e_grava_a_sessao()
    {
        await using var app = await TestApp.StartAsync();
        var expires = DateTime.UtcNow.AddMinutes(40);
        app.SGId.Token = Tokens.User(["TESTE_ADMIN"], expires);

        await app.GetAsync("/api/auth/login");
        var state = app.Cookies[TestApp.StateCookie].Value;

        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/callback", new { code = "abc-123", state });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var (url, body) = Assert.Single(app.SGId.Requests);
        var sent = JsonDocument.Parse(body).RootElement;
        Assert.Equal(FakeSGId.ExchangeUrl, url);
        Assert.Equal(Tokens.SystemId, sent.GetProperty("clientId").GetString());
        Assert.Equal(TestApp.ClientSecret, sent.GetProperty("clientSecret").GetString());
        Assert.Equal("abc-123", sent.GetProperty("accessCode").GetString());

        var session = app.Cookies[TestApp.SessionCookie];
        Assert.Equal(app.SGId.Token, session.Value);
        Assert.True(session.Has("httponly"));
        Assert.True(session.Has("secure"));
        Assert.Equal("lax", session.Attribute("samesite"));
        Assert.Equal("/", session.Attribute("path"));
        Assert.Null(session.Attribute("domain"));

        // O cookie vence junto com o token, nunca depois.
        Assert.InRange(session.Expires!.Value, expires.AddSeconds(-2), expires.AddSeconds(2));

        Assert.False(app.Cookies.ContainsKey(TestApp.StateCookie));
    }

    [Fact]
    public async Task Depois_do_login_o_cookie_autentica_e_me_devolve_o_usuario()
    {
        await using var app = await TestApp.StartAsync();
        app.SGId.Token = Tokens.User(["TESTE_ADMIN", "TESTE_GESTOR"]);

        await app.LoginAsync();
        var me = await BodyAsync(await app.GetAsync("/api/auth/me"));

        Assert.Equal("Colaborador de Teste", me.GetProperty("name").GetString());
        Assert.Equal("colaborador@t2mlab.com", me.GetProperty("email").GetString());
        Assert.Equal(["TESTE_ADMIN", "TESTE_GESTOR"], me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()));
    }

    [Fact]
    public async Task Me_sem_sessao_responde_401()
    {
        await using var app = await TestApp.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Me_aceita_resposta_personalizada()
    {
        await using var app = await TestApp.StartAsync(configure: options =>
            options.CurrentUserResponse = (_, user) => Task.FromResult<object>(new
            {
                user.Name,
                IsAdmin = user.Roles.Contains("TESTE_ADMIN"),
            }));
        app.SGId.Token = Tokens.User(["TESTE_ADMIN"]);

        await app.LoginAsync();
        var me = await BodyAsync(await app.GetAsync("/api/auth/me"));

        Assert.True(me.GetProperty("isAdmin").GetBoolean());
        Assert.Equal("Colaborador de Teste", me.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Callback_sem_o_cookie_de_state_e_recusado_sem_chamar_o_sgid()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/callback", new { code = "abc", state = "qualquer" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Sessão de login inválida", (await BodyAsync(response)).GetProperty("detalhes").GetString());
        Assert.Empty(app.SGId.Requests);
        Assert.False(app.Cookies.ContainsKey(TestApp.SessionCookie));
    }

    [Theory]
    [InlineData("outro-valor")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Callback_com_state_divergente_e_recusado_sem_chamar_o_sgid(string? state)
    {
        await using var app = await TestApp.StartAsync();
        await app.GetAsync("/api/auth/login");

        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/callback", new { code = "abc", state });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.SGId.Requests);
        Assert.False(app.Cookies.ContainsKey(TestApp.SessionCookie));
    }

    [Fact]
    public async Task State_e_de_uso_unico_mesmo_quando_o_callback_falha()
    {
        await using var app = await TestApp.StartAsync();
        await app.GetAsync("/api/auth/login");
        var state = app.Cookies[TestApp.StateCookie].Value;

        await app.SendAsync(HttpMethod.Post, "/api/auth/callback", new { code = "abc", state = "errado" });
        var retry = await app.SendAsync(HttpMethod.Post, "/api/auth/callback", new { code = "abc", state });

        Assert.Equal(HttpStatusCode.BadRequest, retry.StatusCode);
        Assert.Empty(app.SGId.Requests);
    }

    [Theory]
    [InlineData("{\"state\":\"x\"}")]
    [InlineData("{\"code\":\"  \",\"state\":\"x\"}")]
    [InlineData("isto não é json")]
    [InlineData("")]
    public async Task Callback_sem_codigo_e_recusado(string body)
    {
        await using var app = await TestApp.StartAsync();
        await app.GetAsync("/api/auth/login");

        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/callback", raw: body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Código de autenticação ausente", await response.Content.ReadAsStringAsync());
        Assert.Empty(app.SGId.Requests);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, HttpStatusCode.BadRequest, "expirou ou já foi utilizado")]
    [InlineData(HttpStatusCode.Unauthorized, HttpStatusCode.BadRequest, "não foi reconhecido pelo SGId")]
    [InlineData(HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, "não é válido")]
    [InlineData(HttpStatusCode.InternalServerError, HttpStatusCode.BadGateway, "Não foi possível concluir")]
    public async Task Recusa_do_sgid_vira_erro_com_mensagem_para_o_usuario(
        HttpStatusCode fromSGId, HttpStatusCode expected, string message)
    {
        await using var app = await TestApp.StartAsync();
        app.SGId.Response = () => new HttpResponseMessage(fromSGId);

        var response = await app.LoginAsync();

        Assert.Equal(expected, response.StatusCode);
        Assert.Contains(message, (await BodyAsync(response)).GetProperty("detalhes").GetString());
        Assert.False(app.Cookies.ContainsKey(TestApp.SessionCookie));
    }

    [Fact]
    public async Task Sgid_fora_do_ar_responde_502_sem_detalhe_interno()
    {
        await using var app = await TestApp.StartAsync();
        app.SGId.Response = () => throw new HttpRequestException("host interno db-01 recusou a conexão");

        var response = await app.LoginAsync();
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("db-01", text);
        Assert.DoesNotContain(TestApp.ClientSecret, text);
    }

    [Fact]
    public async Task Resposta_do_sgid_sem_token_nao_cria_sessao()
    {
        await using var app = await TestApp.StartAsync();
        app.SGId.Response = () => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
        };

        var response = await app.LoginAsync();

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.False(app.Cookies.ContainsKey(TestApp.SessionCookie));
    }

    [Fact]
    public async Task Token_de_chave_desconhecida_nao_vira_sessao()
    {
        await using var app = await TestApp.StartAsync();
        app.SGId.Token = Tokens.User(["TESTE_ADMIN"], foreignKey: true);

        var response = await app.LoginAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(app.Cookies.ContainsKey(TestApp.SessionCookie));
    }

    [Fact]
    public async Task Token_ja_vencido_nao_vira_sessao()
    {
        await using var app = await TestApp.StartAsync();
        app.SGId.Token = Tokens.User(["TESTE_ADMIN"], DateTime.UtcNow.AddMinutes(-1));

        var response = await app.LoginAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(app.Cookies.ContainsKey(TestApp.SessionCookie));
    }

    [Fact]
    public async Task Dominio_configurado_vale_para_a_sessao_e_nao_para_o_state()
    {
        var settings = TestApp.DefaultSettings();
        settings["SGId:Session:CookieDomain"] = ".t2mlab.com";
        settings["SGId:Session:CookieName"] = "sessao_t2m";
        settings["SGId:Session:Secure"] = "false";
        await using var app = await TestApp.StartAsync(settings);

        await app.LoginAsync();

        var session = app.LastSetCookie["sessao_t2m"];
        Assert.Equal(".t2mlab.com", session.Attribute("domain"));
        Assert.False(session.Has("secure"));
        Assert.True(session.Has("httponly"));
        Assert.Null(app.LastSetCookie[TestApp.StateCookie].Attribute("domain"));
    }

    [Fact]
    public async Task HttpOnly_pode_ser_desligado_so_para_a_sessao()
    {
        var settings = TestApp.DefaultSettings();
        settings["SGId:Session:HttpOnly"] = "false";
        await using var app = await TestApp.StartAsync(settings);

        await app.GetAsync("/api/auth/login");
        Assert.True(app.Cookies[TestApp.StateCookie].Has("httponly"));

        await app.SendAsync(
            HttpMethod.Post, "/api/auth/callback", new { code = "abc", state = app.Cookies[TestApp.StateCookie].Value });

        Assert.False(app.Cookies[TestApp.SessionCookie].Has("httponly"));
    }

    [Fact]
    public async Task Rotas_podem_ser_movidas()
    {
        await using var app = await TestApp.StartAsync(configure: options =>
        {
            options.RoutePrefix = "/conta";
            options.AntiforgeryTokenPath = "/conta/xsrf";
            options.StateCookieName = "meu_state";
        });

        Assert.Equal(HttpStatusCode.Redirect, (await app.GetAsync("/conta/login")).StatusCode);
        Assert.True(app.Cookies.ContainsKey("meu_state"));
        Assert.Equal(HttpStatusCode.NotFound, (await app.GetAsync("/api/auth/login")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetAsync("/conta/xsrf")).StatusCode);
    }
}

public class LogoutAndCsrfTests
{
    [Fact]
    public async Task Logout_sem_token_antiforgery_e_recusado_e_mantem_a_sessao()
    {
        await using var app = await TestApp.StartAsync();
        await app.LoginAsync();

        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/logout");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("antiforgery", await response.Content.ReadAsStringAsync());
        Assert.True(app.Cookies.ContainsKey(TestApp.SessionCookie));
    }

    [Fact]
    public async Task Logout_com_token_antiforgery_apaga_a_sessao()
    {
        var settings = TestApp.DefaultSettings();
        settings["SGId:Session:CookieDomain"] = ".t2mlab.com";
        await using var app = await TestApp.StartAsync(settings);
        await app.LoginAsync();

        var xsrf = await app.AntiforgeryTokenAsync();
        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/logout", xsrf: xsrf);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(app.Cookies.ContainsKey(TestApp.SessionCookie));

        // Apagar exige os mesmos atributos da criação, senão o navegador mantém o cookie.
        var deleted = app.LastSetCookie[TestApp.SessionCookie];
        Assert.Equal(".t2mlab.com", deleted.Attribute("domain"));
        Assert.Equal("/", deleted.Attribute("path"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Token_antiforgery_invalido_e_recusado()
    {
        await using var app = await TestApp.StartAsync();
        await app.LoginAsync();
        await app.AntiforgeryTokenAsync();

        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/logout", xsrf: "forjado");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Logout_por_bearer_dispensa_o_antiforgery()
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.SendAsync(HttpMethod.Post, "/api/auth/logout", bearer: Tokens.User(["TESTE_ADMIN"]));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Logout_anonimo_responde_401_e_nao_400()
    {
        await using var app = await TestApp.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.SendAsync(HttpMethod.Post, "/api/auth/logout")).StatusCode);
    }

    [Fact]
    public async Task Token_antiforgery_exige_sessao()
    {
        await using var app = await TestApp.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetAsync("/api/antiforgery/token")).StatusCode);
    }

    [Fact]
    public async Task Token_antiforgery_vem_com_o_nome_do_header_e_cookie_legivel()
    {
        await using var app = await TestApp.StartAsync();
        await app.LoginAsync();

        var body = await (await app.GetAsync("/api/antiforgery/token")).Content.ReadFromJsonAsync<Dictionary<string, string>>();

        Assert.Equal("X-XSRF-TOKEN", body!["headerName"]);
        Assert.False(string.IsNullOrEmpty(body["token"]));
        Assert.False(app.Cookies["XSRF-TOKEN"].Has("httponly"));
    }

    [Theory]
    [InlineData("/itens")]
    [InlineData("/mvc/itens")]
    public async Task Rotas_da_aplicacao_protegidas_exigem_antiforgery_com_cookie(string path)
    {
        await using var app = await TestApp.StartAsync();
        await app.LoginAsync();

        Assert.Equal(HttpStatusCode.BadRequest, (await app.SendAsync(HttpMethod.Post, path)).StatusCode);

        var xsrf = await app.AntiforgeryTokenAsync();

        Assert.Equal(HttpStatusCode.OK, (await app.SendAsync(HttpMethod.Post, path, xsrf: xsrf)).StatusCode);
    }

    [Theory]
    [InlineData("/itens")]
    [InlineData("/mvc/itens")]
    public async Task Rotas_da_aplicacao_com_bearer_dispensam_antiforgery(string path)
    {
        await using var app = await TestApp.StartAsync();

        var response = await app.SendAsync(HttpMethod.Post, path, bearer: Tokens.User(["TESTE_ADMIN"]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/itens")]
    [InlineData("/mvc/itens")]
    public async Task Rotas_da_aplicacao_anonimas_respondem_401(string path)
    {
        await using var app = await TestApp.StartAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.SendAsync(HttpMethod.Post, path)).StatusCode);
    }
}

public class LoginRegistrationTests
{
    private static IConfiguration Config(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

    [Theory]
    [InlineData("SGId:ClientSecret")]
    [InlineData("SGId:ApiBaseUrl")]
    [InlineData("SGId:LoginUrl")]
    public void Chave_obrigatoria_ausente_impede_a_subida(string key)
    {
        var settings = TestApp.DefaultSettings();
        settings.Remove(key);

        var exception = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddSGIdLogin(Config(settings)));

        Assert.Contains($"'{key}'", exception.Message);
    }

    [Fact]
    public void Url_de_login_precisa_ser_http_completa()
    {
        var settings = TestApp.DefaultSettings();
        settings["SGId:LoginUrl"] = "sgid.exemplo.test";

        var exception = Assert.Throws<InvalidOperationException>(
            () => new ServiceCollection().AddSGIdLogin(Config(settings)));

        Assert.Contains("'SGId:LoginUrl'", exception.Message);
    }

    [Fact]
    public async Task Chaves_antigas_da_intranet_continuam_funcionando()
    {
        await using var app = await TestApp.StartAsync(new Dictionary<string, string?>
        {
            ["JwtSettings:SystemId"] = Tokens.SystemId,
            ["JwtSettings:PublicKey"] = Tokens.PublicKey,
            ["SGId:ClientId"] = Tokens.SystemId,
            ["SGId:ClientSecret"] = TestApp.ClientSecret,
            ["SGId:LoginUrl"] = FakeSGId.LoginUrl,
            ["SGId:TokenExchangeUrl"] = FakeSGId.ExchangeUrl,
            ["Session:CookieName"] = "t2m_sso",
            ["Session:SecureCookie"] = "false",
        });

        var response = await app.LoginAsync();

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(FakeSGId.ExchangeUrl, app.SGId.Requests[0].Url);
        Assert.False(app.Cookies[TestApp.SessionCookie].Has("secure"));
        Assert.Equal(HttpStatusCode.OK, (await app.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public void Mapear_sem_AddSGIdAuthentication_falha_com_mensagem_clara()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSGIdLogin(Config(TestApp.DefaultSettings()));
        builder.Services.AddAuthorization();
        var app = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => app.MapSGIdLogin());

        Assert.Contains("AddSGIdAuthentication", exception.Message);
    }

    [Fact]
    public void Mapear_sem_AddSGIdLogin_falha_com_mensagem_clara()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSGIdAuthentication(Config(TestApp.DefaultSettings()));
        var app = builder.Build();

        var exception = Assert.Throws<InvalidOperationException>(() => app.MapSGIdLogin());

        Assert.Contains("AddSGIdLogin", exception.Message);
    }

    [Fact]
    public async Task Sem_o_pacote_de_login_o_cookie_nao_e_credencial()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSGIdAuthentication(Config(TestApp.DefaultSettings()));
        builder.Services.AddAuthorization();
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/protegido", () => "ok").RequireAuthorization();
        await app.StartAsync();

        var request = new HttpRequestMessage(HttpMethod.Get, "/protegido");
        request.Headers.Add("Cookie", $"{TestApp.SessionCookie}={Tokens.User(["TESTE_ADMIN"])}");

        Assert.Equal(HttpStatusCode.Unauthorized, (await app.GetTestClient().SendAsync(request)).StatusCode);
    }
}

public class AutoValidateAntiforgeryTests
{
    [Fact]
    public async Task Filtro_global_protege_mutacoes_e_libera_leituras()
    {
        await using var app = await TestApp.StartAsync(globalAutoValidate: true);
        await app.LoginAsync();

        Assert.Equal(HttpStatusCode.OK, (await app.GetAsync("/mvc/livre")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.SendAsync(HttpMethod.Post, "/mvc/livre")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await app.SendAsync(HttpMethod.Delete, "/mvc/livre")).StatusCode);

        var xsrf = await app.AntiforgeryTokenAsync();

        Assert.Equal(HttpStatusCode.OK, (await app.SendAsync(HttpMethod.Post, "/mvc/livre", xsrf: xsrf)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await app.SendAsync(HttpMethod.Delete, "/mvc/livre", xsrf: xsrf)).StatusCode);
    }

    [Fact]
    public async Task Filtro_global_dispensa_bearer()
    {
        await using var app = await TestApp.StartAsync(globalAutoValidate: true);

        var response = await app.SendAsync(HttpMethod.Post, "/mvc/livre", bearer: Tokens.User(["TESTE_ADMIN"]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Endpoints_protegidos_anunciam_o_metadado_para_a_documentacao()
    {
        await using var app = await TestApp.StartAsync();

        bool Requires(string pattern, string method) => app.Endpoints
            .Where(e => e.RoutePattern.RawText?.Trim('/') == pattern.Trim('/'))
            .Where(e => e.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods.Contains(method) ?? false)
            .Any(e => e.Metadata.GetMetadata<ISGIdAntiforgeryMetadata>() is not null);

        Assert.True(Requires("/api/auth/logout", "POST"));
        Assert.True(Requires("/mvc/itens", "POST"));
        Assert.False(Requires("/api/auth/callback", "POST"));
        Assert.False(Requires("/api/auth/me", "GET"));
    }
}

[ApiController]
[Route("mvc/livre")]
public class LivreController : ControllerBase
{
    [HttpGet]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public IActionResult Ler() => Ok();

    [HttpPost]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public IActionResult Criar() => Ok();

    [HttpDelete]
    [Microsoft.AspNetCore.Authorization.Authorize]
    public IActionResult Apagar() => Ok();
}
