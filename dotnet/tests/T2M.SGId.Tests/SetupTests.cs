using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using T2M.SGId.Authentication;
using T2M.SGId.Client;
using T2M.SGId.Login;

namespace T2M.SGId.Tests;

public class SetupTests
{
    private const string SystemId = "ec2f49bf-b05a-4ca7-aca6-e60126b2a208";
    private const string Frontend = "https://meusistema.t2mlab.com";

    private static readonly RSA Rsa = CreateKey();

    private static RSA CreateKey()
    {
        var rsa = RSA.Create(2048);
        rsa.ExportParameters(false);
        return rsa;
    }

    private static string Token(params string[] roles) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Subject = new ClaimsIdentity(
        [
            new Claim(SGIdClaimTypes.Email, "colaborador@t2mlab.com"),
            new Claim(SGIdClaimTypes.Nome, "Colaborador de Teste"),
            new Claim(SGIdClaimTypes.Sistemas, $"{SystemId}:{string.Join(",", roles)}"),
        ]),
        Expires = DateTime.UtcNow.AddHours(1),
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(Rsa), SecurityAlgorithms.RsaSha256),
    });

    private static Dictionary<string, string?> Settings(bool cors = true, bool dataCore = false) => new()
    {
        ["SGId:ClientId"] = SystemId,
        ["SGId:ClientSecret"] = "segredo-de-teste",
        ["SGId:PublicKey"] = Convert.ToBase64String(Rsa.ExportSubjectPublicKeyInfo()),
        ["SGId:ApiBaseUrl"] = "https://apis.exemplo.test/api.sgid-dev",
        ["SGId:LoginUrl"] = "https://sgid.exemplo.test/",
        ["Cors:AllowedOrigins:0"] = cors ? Frontend + "/" : null,
        ["DataCore:BaseUrl"] = dataCore ? "https://apis.exemplo.test/api.datacore-dev" : null,
    };

    private static async Task<WebApplication> StartAsync(
        Dictionary<string, string?> settings, Action<SGIdSetup>? configure = null, HttpMessageHandler? upstream = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings);

        builder.Services.AddSGId(builder.Configuration, configure);
        builder.Services.AddControllers().AddApplicationPart(typeof(SetupTests).Assembly);

        if (upstream is not null)
            builder.Services.ConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = upstream));

        var app = builder.Build();
        app.UseSGId();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }

    private static async Task<string> SessionCookieAsync(WebApplication app, string token)
    {
        var client = app.GetTestClient();
        var login = await client.GetAsync("/api/auth/login");
        var state = login.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("sgid_auth_state="));
        var stateValue = state[(state.IndexOf('=') + 1)..state.IndexOf(';')];

        var callback = new HttpRequestMessage(HttpMethod.Post, "/api/auth/callback")
        {
            Content = JsonContent.Create(new { code = "abc", state = stateValue }),
        };
        callback.Headers.Add("Cookie", $"sgid_auth_state={stateValue}");

        var response = await client.SendAsync(callback);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var session = response.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("t2m_sso="));
        return session[..session.IndexOf(';')];
    }

    [Fact]
    public async Task Duas_linhas_ligam_login_me_e_antiforgery_global()
    {
        var upstream = new Upstream(Token("TESTE_COLABORADOR"));
        await using var app = await StartAsync(
            Settings(),
            sgid => sgid.CurrentUser = (_, user) => new { user.Name, Admin = false },
            upstream);
        var client = app.GetTestClient();
        var cookie = await SessionCookieAsync(app, upstream.Token);

        var me = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        me.Headers.Add("Cookie", cookie);
        var body = JsonDocument.Parse(await (await client.SendAsync(me)).Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Colaborador de Teste", body.GetProperty("name").GetString());
        Assert.False(body.GetProperty("admin").GetBoolean());

        // Controller sem atributo nenhum: o filtro global exige o token antiforgery.
        var post = new HttpRequestMessage(HttpMethod.Post, "/itens");
        post.Headers.Add("Cookie", cookie);
        var refused = await client.SendAsync(post);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("Antiforgery", await refused.Content.ReadAsStringAsync());

        // Com Bearer não há CSRF possível: passa sem o token.
        var bearer = new HttpRequestMessage(HttpMethod.Post, "/itens");
        bearer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", upstream.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(bearer)).StatusCode);
    }

    [Fact]
    public async Task Cors_libera_so_as_origens_configuradas_com_credenciais()
    {
        await using var app = await StartAsync(Settings(), sgid => sgid.ExposedHeaders = ["X-Pagination"]);
        var client = app.GetTestClient();

        var allowed = new HttpRequestMessage(HttpMethod.Get, "/itens");
        allowed.Headers.Add("Origin", Frontend);
        var response = await client.SendAsync(allowed);
        Assert.Equal(Frontend, response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains("X-Pagination", response.Headers.GetValues("Access-Control-Expose-Headers").Single());

        var other = new HttpRequestMessage(HttpMethod.Get, "/itens");
        other.Headers.Add("Origin", "https://outro-site.com");
        Assert.False((await client.SendAsync(other)).Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Sem_login_so_valida_bearer_e_nao_cria_rotas()
    {
        await using var app = await StartAsync(Settings(cors: false), sgid => sgid.Login = false);
        var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/auth/login")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/itens/protegido")).StatusCode);

        var bearer = new HttpRequestMessage(HttpMethod.Get, "/itens/protegido");
        bearer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token("TESTE_COLABORADOR"));
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(bearer)).StatusCode);
    }

    [Fact]
    public async Task DataCore_so_e_registrado_quando_configurado()
    {
        await using (var without = await StartAsync(Settings()))
        {
            Assert.Null(without.Services.GetService<IDataCoreClient>());
            Assert.NotNull(without.Services.GetService<ISGIdTokenProvider>());
        }

        await using var with = await StartAsync(Settings(dataCore: true));
        using var scope = with.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetService<IDataCoreClient>());
    }

    [Fact]
    public void UseSGId_sem_AddSGId_explica_o_que_falta()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var app = builder.Build();

        var error = Assert.Throws<InvalidOperationException>(() => app.UseSGId());
        Assert.Contains("AddSGId", error.Message);
    }

    [Fact]
    public void Configuracao_incompleta_impede_a_subida()
    {
        var settings = Settings();
        settings["SGId:LoginUrl"] = "";
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(settings);

        var error = Assert.Throws<InvalidOperationException>(() => builder.Services.AddSGId(builder.Configuration));
        Assert.Contains("LoginUrl", error.Message);
    }

    private sealed class Upstream(string token) : HttpMessageHandler
    {
        public string Token { get; } = token;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"accessToken":"{{Token}}"}""", Encoding.UTF8, "application/json"),
            });
    }
}

[ApiController]
[Route("itens")]
public class ItensController : ControllerBase
{
    [HttpGet]
    [AllowAnonymous]
    public IActionResult Listar() => Ok();

    [HttpGet("protegido")]
    [Authorize]
    public IActionResult Protegido() => Ok();

    [HttpPost]
    [Authorize]
    public IActionResult Criar() => Ok();
}
