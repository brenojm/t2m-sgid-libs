using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;

namespace T2M.SGId.Client.Tests;

/// <summary>SGId e DataCore de mentira: responde às chamadas e guarda o que recebeu.</summary>
internal sealed class FakeBackend : HttpMessageHandler
{
    public const string SGIdUrl = "https://apis.exemplo.test/api.sgid-dev";
    public const string DataCoreUrl = "https://apis.exemplo.test/api.datacore-dev";
    public const string TokenUrl = SGIdUrl + "/api/token";

    private readonly object _gate = new();
    private readonly List<Recorded> _requests = [];
    private int _tokensIssued;

    /// <summary>Validade informada em <c>expires_in</c>.</summary>
    public int ExpiresIn { get; set; } = 3600;

    /// <summary>Resposta do endpoint de token; nulo emite um token novo a cada chamada.</summary>
    public Func<HttpResponseMessage>? TokenResponse { get; set; }

    /// <summary>Resposta das demais rotas.</summary>
    public Func<Recorded, HttpResponseMessage> Api { get; set; } = _ => Json("[]");

    /// <summary>Atraso na emissão do token, para provocar concorrência.</summary>
    public TimeSpan TokenDelay { get; set; } = TimeSpan.Zero;

    public IReadOnlyList<Recorded> Requests
    {
        get { lock (_gate) return _requests.ToList(); }
    }

    public IReadOnlyList<Recorded> TokenRequests => Requests.Where(r => r.Url == TokenUrl).ToList();

    public IReadOnlyList<Recorded> ApiRequests => Requests.Where(r => r.Url != TokenUrl).ToList();

    public static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var recorded = new Recorded(
            request.Method.Method,
            request.RequestUri!.AbsoluteUri,
            request.Headers.Authorization?.ToString(),
            request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));

        lock (_gate)
            _requests.Add(recorded);

        if (recorded.Url != TokenUrl)
            return Api(recorded);

        if (TokenDelay > TimeSpan.Zero)
            await Task.Delay(TokenDelay, cancellationToken);

        if (TokenResponse is not null)
            return TokenResponse();

        var number = Interlocked.Increment(ref _tokensIssued);

        return Json($$"""{"access_token":"token-{{number}}","token_type":"Bearer","expires_in":{{ExpiresIn}}}""");
    }

    internal sealed record Recorded(string Method, string Url, string? Authorization, string? Body);
}

internal sealed class FakeClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 16, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>Monta o contêiner como uma aplicação faria, trocando só a rede e o relógio.</summary>
internal sealed class Harness : IDisposable
{
    public const string ClientId = "ec2f49bf-b05a-4ca7-aca6-e60126b2a208";
    public const string ClientSecret = "segredo-de-teste-que-nao-pode-vazar";

    private readonly ServiceProvider _provider;

    private Harness(ServiceProvider provider, FakeBackend backend, FakeClock clock)
    {
        _provider = provider;
        Backend = backend;
        Clock = clock;
    }

    public FakeBackend Backend { get; }

    public FakeClock Clock { get; }

    public ISGIdTokenProvider Tokens => _provider.GetRequiredService<ISGIdTokenProvider>();

    public IDataCoreClient DataCore => _provider.GetRequiredService<IDataCoreClient>();

    public ISGIdDirectoryClient Directory => _provider.GetRequiredService<ISGIdDirectoryClient>();

    public static Dictionary<string, string?> DefaultSettings() => new()
    {
        ["SGId:ClientId"] = ClientId,
        ["SGId:ClientSecret"] = ClientSecret,
        ["SGId:ApiBaseUrl"] = FakeBackend.SGIdUrl,
        ["DataCore:BaseUrl"] = FakeBackend.DataCoreUrl,
    };

    public static IConfiguration Config(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

    public static Harness Create(Dictionary<string, string?>? settings = null)
    {
        var backend = new FakeBackend();
        var clock = new FakeClock();
        var services = new ServiceCollection();

        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.None));
        services.AddSingleton<TimeProvider>(clock);

        services
            .AddSGIdClient(Config(settings ?? DefaultSettings()))
            .AddDataCoreClient()
            .AddSGIdDirectoryClient();

        // Toda chamada HTTP, de qualquer cliente, cai no backend de mentira.
        services.ConfigureAll<HttpClientFactoryOptions>(options =>
            options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = backend));

        return new Harness(services.BuildServiceProvider(), backend, clock);
    }

    public void Dispose() => _provider.Dispose();
}
