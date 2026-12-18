using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using T2M.SGId.Authentication;

namespace T2M.SGId.Login;

/// <summary>Registro e rotas do login do SGId concluído no servidor.</summary>
public static class SGIdLoginExtensions
{
    private const string LogCategory = "T2M.SGId.Login";
    private const string Tag = "Autenticação";
    private const string InvalidSession = "Sessão de login inválida ou expirada. Tente novamente.";

    /// <summary>
    /// Registra o login no servidor e passa a aceitar o cookie de sessão como credencial.
    /// </summary>
    /// <remarks>
    /// Exige <c>SGId:ClientId</c>, <c>SGId:ClientSecret</c>, <c>SGId:ApiBaseUrl</c> e
    /// <c>SGId:LoginUrl</c>. Requer também <c>AddSGIdAuthentication</c>, que valida o token
    /// guardado no cookie. As rotas são criadas por <see cref="MapSGIdLogin"/>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">A configuração está incompleta ou inválida.</exception>
    public static IServiceCollection AddSGIdLogin(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<SGIdLoginOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSGIdConfiguration(configuration, SGIdRequirements.Login);

        var login = services.AddOptions<SGIdLoginOptions>();
        if (configure is not null)
            login.Configure(configure);

        // O cookie só vira credencial quando o login no servidor está registrado.
        services.PostConfigure<SGIdAuthenticationOptions>(options => options.AcceptSessionCookie = true);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<SGIdSessionCookies>();
        services.AddHttpClient<ISGIdLoginClient, SGIdLoginClient>(client => client.Timeout = TimeSpan.FromSeconds(30));

        services.AddAntiforgery(options =>
        {
            options.HeaderName = SGIdAntiforgery.HeaderName;

            // Legível por script de propósito: o frontend lê o valor e o devolve no header.
            // O cookie de sessão continua HttpOnly.
            options.Cookie.Name = SGIdAntiforgery.CookieName;
            options.Cookie.HttpOnly = false;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        });

        return services;
    }

    /// <summary>
    /// Cria as rotas de login: <c>GET login</c>, <c>POST callback</c>, <c>GET me</c> e
    /// <c>POST logout</c> sob <see cref="SGIdLoginOptions.RoutePrefix"/>, e a rota do token
    /// antiforgery.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// <c>AddSGIdLogin</c> ou <c>AddSGIdAuthentication</c> não foi chamado.
    /// </exception>
    public static IEndpointConventionBuilder MapSGIdLogin(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var services = endpoints.ServiceProvider;

        if (services.GetService<SGIdSessionCookies>() is null)
            throw new InvalidOperationException("Chame AddSGIdLogin antes de MapSGIdLogin.");

        if (services.GetService<SGIdAuthenticationMarker>() is null)
            throw new InvalidOperationException(
                "O login do SGId precisa de AddSGIdAuthentication, que valida o token guardado no cookie de sessão.");

        var options = services.GetRequiredService<IOptions<SGIdLoginOptions>>().Value;

        var root = endpoints.MapGroup(string.Empty).AddEndpointFilter(async (context, next) =>
        {
            // Nada destas rotas deve ficar em cache de navegador ou de proxy.
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });

        var auth = root.MapGroup(options.RoutePrefix);

        auth.WithTags(Tag);

        auth.MapGet("/login", StartLogin)
            .AllowAnonymous()
            .WithSummary("Inicia o login no SGId.")
            .WithDescription("Grava o cookie de state e redireciona o navegador para o SGId.")
            .Produces(StatusCodes.Status302Found);

        auth.MapPost("/callback", CompleteLoginAsync)
            .AllowAnonymous()
            .WithSummary("Conclui o login a partir do código devolvido pelo SGId.")
            .WithDescription("Confere o state, troca o código pelo token no servidor e grava o cookie de sessão.")
            .Accepts<SGIdCallbackRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<SGIdErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<SGIdErrorResponse>(StatusCodes.Status502BadGateway);

        auth.MapGet("/me", CurrentUserAsync)
            .RequireAuthorization()
            .WithSummary("Identidade do usuário autenticado.")
            .Produces<SGIdCurrentUser>()
            .Produces<SGIdErrorResponse>(StatusCodes.Status401Unauthorized);

        auth.MapPost("/logout", Logout)
            .RequireAuthorization()
            .RequireSGIdAntiforgery()
            .WithSummary("Encerra a sessão neste sistema.")
            .Produces(StatusCodes.Status204NoContent)
            .Produces<SGIdErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<SGIdErrorResponse>(StatusCodes.Status401Unauthorized);

        root.MapGet(options.AntiforgeryTokenPath, AntiforgeryToken)
            .RequireAuthorization()
            .WithTags(Tag)
            .WithSummary("Emite o token antiforgery para as operações que alteram estado.")
            .Produces<SGIdAntiforgeryToken>()
            .Produces<SGIdErrorResponse>(StatusCodes.Status401Unauthorized);

        return root;
    }

    private static IResult StartLogin(HttpContext http, ISGIdLoginClient client, SGIdSessionCookies cookies)
    {
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

        cookies.WriteState(http.Response, state);

        return Results.Redirect(client.BuildLoginUrl(state).ToString());
    }

    private static async Task<IResult> CompleteLoginAsync(
        HttpContext http,
        ISGIdLoginClient client,
        SGIdSessionCookies cookies,
        IOptionsMonitor<JwtBearerOptions> jwtOptions,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger(LogCategory);
        var expectedState = cookies.ReadState(http.Request);

        // O cookie de state é de uso único, qualquer que seja o desfecho.
        cookies.ClearState(http.Response);

        var request = await ReadCallbackAsync(http);

        if (string.IsNullOrWhiteSpace(request?.Code))
            return BadRequest(http, "Código de autenticação ausente.");

        if (string.IsNullOrWhiteSpace(expectedState))
        {
            // O cookie não voltou: problema de navegador ou dos atributos do cookie, por
            // exemplo frontend em http e API em https.
            logger.LogWarning("Callback sem o cookie de state: o navegador não o enviou.");
            return BadRequest(http, InvalidSession);
        }

        if (!StateMatches(expectedState, request.State))
        {
            logger.LogWarning("State divergente no callback.");
            return BadRequest(http, InvalidSession);
        }

        string token;

        try
        {
            token = await client.ExchangeCodeForTokenAsync(request.Code, http.RequestAborted);
        }
        catch (SGIdLoginException exception)
        {
            return exception.UpstreamUnavailable
                ? Error(http, StatusCodes.Status502BadGateway, "Serviço indisponível", exception.Message)
                : BadRequest(http, exception.Message);
        }

        // Mesmas regras aplicadas a toda requisição: assinatura, algoritmo e expiração.
        var parameters = jwtOptions.Get(JwtBearerDefaults.AuthenticationScheme).TokenValidationParameters;
        var validation = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);

        if (!validation.IsValid)
        {
            logger.LogWarning(
                "Token recebido do SGId não passou na validação: {FailureType}",
                validation.Exception?.GetType().Name);

            return BadRequest(http, "Não foi possível concluir a autenticação. Tente novamente.");
        }

        cookies.WriteSession(
            http.Response, token, new DateTimeOffset(validation.SecurityToken.ValidTo, TimeSpan.Zero));

        return Results.NoContent();
    }

    private static async Task<IResult> CurrentUserAsync(HttpContext http, IOptions<SGIdLoginOptions> options)
    {
        var user = new SGIdCurrentUser(
            http.User.GetSGIdNome() ?? string.Empty,
            http.User.GetSGIdEmail() ?? string.Empty,
            http.User.GetSGIdRoles());

        return options.Value.CurrentUserResponse is { } customize
            ? Results.Json(await customize(http, user))
            : Results.Json(user);
    }

    private static IResult Logout(HttpContext http, SGIdSessionCookies cookies)
    {
        cookies.ClearSession(http.Response);
        cookies.ClearState(http.Response);

        return Results.NoContent();
    }

    private static IResult AntiforgeryToken(HttpContext http, IAntiforgery antiforgery)
    {
        var tokens = antiforgery.GetAndStoreTokens(http);

        return Results.Json(new SGIdAntiforgeryToken(tokens.RequestToken!, tokens.HeaderName!));
    }

    private static async Task<SGIdCallbackRequest?> ReadCallbackAsync(HttpContext http)
    {
        try
        {
            return await http.Request.ReadFromJsonAsync<SGIdCallbackRequest>(http.RequestAborted);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // Corpo ausente, malformado ou com outro Content-Type: tratado como sem código.
            return null;
        }
    }

    /// <summary>Comparação em tempo fixo, para não revelar o valor pelo tempo de resposta.</summary>
    private static bool StateMatches(string expected, string? received) =>
        !string.IsNullOrEmpty(received)
        && CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(received));

    private static IResult BadRequest(HttpContext http, string detalhes) =>
        Error(http, StatusCodes.Status400BadRequest, "Requisição inválida", detalhes);

    private static IResult Error(HttpContext http, int status, string titulo, string detalhes) =>
        Results.Json(
            new SGIdErrorResponse(titulo, status, "Autenticação", detalhes, $"{http.Request.Method} {http.Request.Path}"),
            statusCode: status);
}

/// <summary>Código e state lidos pelo frontend na URL de retorno do SGId.</summary>
/// <param name="Code">Código de uso único devolvido pelo SGId.</param>
/// <param name="State">Valor gerado no início do login.</param>
public sealed record SGIdCallbackRequest(string? Code, string? State);

/// <summary>Token antiforgery e o header em que deve ser devolvido.</summary>
/// <param name="Token">Valor a enviar.</param>
/// <param name="HeaderName">Nome do header.</param>
public sealed record SGIdAntiforgeryToken(string Token, string HeaderName);
