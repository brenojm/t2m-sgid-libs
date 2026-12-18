using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace T2M.SGId.Authentication.Tests;

/// <summary>
/// API mínima em memória, protegida pelo pacote, para exercitar a validação de verdade.
/// </summary>
internal sealed class TestApi : IAsyncDisposable
{
    public const string AdminRole = "TESTE_ADMIN";
    public const string CookieName = "t2m_sso";

    private readonly WebApplication _app;

    private TestApi(WebApplication app, CapturingLoggerProvider logs)
    {
        _app = app;
        Logs = logs;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public CapturingLoggerProvider Logs { get; }

    public static Dictionary<string, string?> DefaultSettings() => new()
    {
        ["SGId:ClientId"] = TestTokens.SystemId,
        ["SGId:PublicKey"] = TestTokens.PublicKeyBase64,
        ["SGId:ClockSkewSeconds"] = "0",
    };

    public static async Task<TestApi> StartAsync(
        Dictionary<string, string?>? settings = null,
        Action<SGIdAuthenticationOptions>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        var logs = new CapturingLoggerProvider();

        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(logs);
        builder.Configuration.AddInMemoryCollection(settings ?? DefaultSettings());

        builder.Services.AddSGIdAuthentication(builder.Configuration, configure);
        builder.Services.AddAuthorization();

        var app = builder.Build();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/me", (ClaimsPrincipal user) => Results.Ok(new MeResponse(
            user.Identity?.Name,
            user.GetSGIdEmail(),
            user.FindFirst(ClaimTypes.Email)?.Value,
            user.GetSGIdMatricula(),
            user.GetSGIdUsuarioId(),
            user.GetSGIdRoles(),
            user.IsSGIdClientToken(),
            user.FindFirst("extra")?.Value))).RequireAuthorization();

        app.MapGet("/admin", () => Results.Ok()).RequireAuthorization(policy => policy.RequireRole(AdminRole));

        await app.StartAsync();

        return new TestApi(app, logs);
    }

    public Task<HttpResponseMessage> GetAsync(string path, string? bearer = null, string? cookie = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);

        if (bearer is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        if (cookie is not null)
            request.Headers.Add("Cookie", $"{CookieName}={cookie}");

        return Client.SendAsync(request);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }
}

internal sealed record MeResponse(
    string? Name,
    string? Email,
    string? ClaimTypesEmail,
    string? Matricula,
    string? UsuarioId,
    IReadOnlyList<string> Roles,
    bool IsClient,
    string? Extra);

internal sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly List<string> _messages = [];

    public IReadOnlyList<string> Messages
    {
        get { lock (_messages) return _messages.ToList(); }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this);

    public void Dispose()
    {
    }

    private sealed class Logger(CapturingLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;

            lock (owner._messages)
                owner._messages.Add(formatter(state, exception) + (exception is null ? "" : " | " + exception));
        }
    }
}
