using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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

namespace T2M.SGId.Login.Tests;

/// <summary>Tokens no formato do SGId.</summary>
internal static class Tokens
{
    public const string SystemId = "ec2f49bf-b05a-4ca7-aca6-e60126b2a208";

    // A chave é gerada já na inicialização estática. RSA.Create(2048) no Windows gera a
    // chave no primeiro uso, e testes em paralelo disputavam essa geração: um assinava com
    // uma chave e a API era configurada com a pública de outra.
    private static readonly RSA Rsa = CreateKey();
    private static readonly RSA ForeignRsa = CreateKey();

    private static RSA CreateKey()
    {
        var rsa = RSA.Create(2048);
        rsa.ExportParameters(false);
        return rsa;
    }

    public static string PublicKey => Convert.ToBase64String(Rsa.ExportSubjectPublicKeyInfo());

    public static string User(string[] roles, DateTime? expiresAtUtc = null, bool foreignKey = false)
    {
        var expires = expiresAtUtc ?? DateTime.UtcNow.AddHours(1);

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim(SGIdClaimTypes.UsuarioId, "42"),
                new Claim(SGIdClaimTypes.Email, "colaborador@t2mlab.com"),
                new Claim(SGIdClaimTypes.Nome, "Colaborador de Teste"),
                new Claim(SGIdClaimTypes.Sistemas, $"{SystemId}:{string.Join(",", roles)}"),
            ]),
            NotBefore = DateTime.UtcNow < expires ? DateTime.UtcNow.AddMinutes(-1) : expires.AddMinutes(-5),
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new RsaSecurityKey(foreignKey ? ForeignRsa : Rsa), SecurityAlgorithms.RsaSha256),
        });
    }
}

/// <summary>SGId de mentira: responde à troca do código e guarda o que recebeu.</summary>
internal sealed class FakeSGId : HttpMessageHandler
{
    public const string ApiUrl = "https://apis.exemplo.test/api.sgid-dev";
    public const string LoginUrl = "https://sgid.exemplo.test/";
    public const string ExchangeUrl = ApiUrl + "/api/Colaborador/login/getToken";

    private readonly List<(string Url, string Body)> _requests = [];

    /// <summary>Token devolvido na troca.</summary>
    public string Token { get; set; } = Tokens.User(["TESTE_COLABORADOR"]);

    /// <summary>Resposta alternativa da troca.</summary>
    public Func<HttpResponseMessage>? Response { get; set; }

    public IReadOnlyList<(string Url, string Body)> Requests => _requests;

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        _requests.Add((request.RequestUri!.AbsoluteUri, await request.Content!.ReadAsStringAsync(cancellationToken)));

        return Response?.Invoke() ?? new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($$"""{"accessToken":"{{Token}}"}""", Encoding.UTF8, "application/json"),
        };
    }
}

/// <summary>Cookie como o navegador o guardaria.</summary>
internal sealed record StoredCookie(string Name, string Value, string Attributes)
{
    public bool Has(string attribute) =>
        Attributes.Split(';', StringSplitOptions.TrimEntries)
            .Any(a => a.Equals(attribute, StringComparison.OrdinalIgnoreCase));

    public string? Attribute(string name) =>
        Attributes.Split(';', StringSplitOptions.TrimEntries)
            .Where(a => a.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
            .Select(a => a[(name.Length + 1)..])
            .FirstOrDefault();

    public DateTimeOffset? Expires =>
        Attribute("expires") is { } value ? DateTimeOffset.Parse(value) : null;
}

/// <summary>API em memória com os dois pacotes, e um "navegador" que guarda cookies.</summary>
internal sealed class TestApp : IAsyncDisposable
{
    public const string ClientSecret = "segredo-de-teste";
    public const string SessionCookie = "t2m_sso";
    public const string StateCookie = "sgid_auth_state";

    private readonly WebApplication _app;
    private readonly HttpClient _client;
    private readonly Dictionary<string, StoredCookie> _cookies = [];

    private TestApp(WebApplication app, FakeSGId sgid)
    {
        _app = app;
        _client = app.GetTestClient();
        SGId = sgid;
    }

    public FakeSGId SGId { get; }

    /// <summary>Endpoints registrados, para conferir metadados.</summary>
    public IReadOnlyList<Microsoft.AspNetCore.Routing.RouteEndpoint> Endpoints =>
        _app.Services.GetRequiredService<Microsoft.AspNetCore.Routing.EndpointDataSource>()
            .Endpoints.OfType<Microsoft.AspNetCore.Routing.RouteEndpoint>().ToList();

    /// <summary>Cookies vivos no "navegador".</summary>
    public IReadOnlyDictionary<string, StoredCookie> Cookies => _cookies;

    /// <summary>Último Set-Cookie recebido para cada nome, inclusive os que apagam.</summary>
    public Dictionary<string, StoredCookie> LastSetCookie { get; } = [];

    public static Dictionary<string, string?> DefaultSettings() => new()
    {
        ["SGId:ClientId"] = Tokens.SystemId,
        ["SGId:ClientSecret"] = ClientSecret,
        ["SGId:PublicKey"] = Tokens.PublicKey,
        ["SGId:ApiBaseUrl"] = FakeSGId.ApiUrl,
        ["SGId:LoginUrl"] = FakeSGId.LoginUrl,
        ["SGId:ClockSkewSeconds"] = "0",
    };

    public static async Task<TestApp> StartAsync(
        Dictionary<string, string?>? settings = null,
        Action<SGIdLoginOptions>? configure = null,
        bool globalAutoValidate = false)
    {
        var sgid = new FakeSGId();
        var builder = WebApplication.CreateBuilder();

        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(settings ?? DefaultSettings());

        builder.Services.AddSGIdAuthentication(builder.Configuration);
        builder.Services.AddSGIdLogin(builder.Configuration, configure);
        builder.Services.AddAuthorization();
        builder.Services
            .AddControllers(options =>
            {
                if (globalAutoValidate)
                    options.Filters.Add<AutoValidateSGIdAntiforgeryAttribute>();
            })
            .AddApplicationPart(typeof(TestApp).Assembly);

        builder.Services.ConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = sgid));

        var app = builder.Build();

        app.UseAuthentication();
        app.UseAuthorization();
        app.MapSGIdLogin();
        app.MapControllers();
        app.MapPost("/itens", () => Results.Ok()).RequireAuthorization().RequireSGIdAntiforgery();

        await app.StartAsync();

        return new TestApp(app, sgid);
    }

    public async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string path, object? json = null, string? bearer = null, string? xsrf = null, string? raw = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (json is not null)
            request.Content = JsonContent.Create(json);

        if (raw is not null)
            request.Content = new StringContent(raw, Encoding.UTF8, "application/json");

        if (bearer is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        if (xsrf is not null)
            request.Headers.Add("X-XSRF-TOKEN", xsrf);

        if (_cookies.Count > 0)
            request.Headers.Add("Cookie", string.Join("; ", _cookies.Values.Select(c => $"{c.Name}={c.Value}")));

        var response = await _client.SendAsync(request);

        if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            foreach (var header in setCookies)
                Store(header);
        }

        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path, string? bearer = null) =>
        SendAsync(HttpMethod.Get, path, bearer: bearer);

    /// <summary>Faz o login completo e devolve a resposta do callback.</summary>
    public async Task<HttpResponseMessage> LoginAsync()
    {
        await GetAsync("/api/auth/login");

        return await SendAsync(
            HttpMethod.Post, "/api/auth/callback", new { code = Guid.NewGuid().ToString(), state = _cookies[StateCookie].Value });
    }

    public async Task<string> AntiforgeryTokenAsync()
    {
        var response = await GetAsync("/api/antiforgery/token");
        var body = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>();

        return body!["token"];
    }

    public void DropCookie(string name) => _cookies.Remove(name);

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private void Store(string header)
    {
        var separator = header.IndexOf(';');
        var pair = separator < 0 ? header : header[..separator];
        var attributes = separator < 0 ? string.Empty : header[(separator + 1)..];
        var equals = pair.IndexOf('=');

        var cookie = new StoredCookie(
            pair[..equals].Trim(), Uri.UnescapeDataString(pair[(equals + 1)..]), attributes);

        LastSetCookie[cookie.Name] = cookie;

        // Valor vazio com data no passado é a forma de apagar.
        if (cookie.Value.Length == 0 || cookie.Expires < DateTimeOffset.UtcNow)
            _cookies.Remove(cookie.Name);
        else
            _cookies[cookie.Name] = cookie;
    }
}

[ApiController]
[Route("mvc/itens")]
public class ItensController : ControllerBase
{
    [HttpPost]
    [Microsoft.AspNetCore.Authorization.Authorize]
    [ValidateSGIdAntiforgery]
    public IActionResult Criar() => Ok();
}
