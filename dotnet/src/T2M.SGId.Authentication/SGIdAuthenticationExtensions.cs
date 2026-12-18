using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace T2M.SGId.Authentication;

/// <summary>Registro da autenticação contra os tokens emitidos pelo SGId.</summary>
public static class SGIdAuthenticationExtensions
{
    private const string LogCategory = "T2M.SGId.Authentication";
    private const string BearerPrefix = "Bearer ";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Registra a validação dos tokens do SGId e a projeção das roles deste sistema.
    /// </summary>
    /// <remarks>
    /// O SGId assina os tokens com RSA (RS256) e não emite <c>iss</c> nem <c>aud</c>; por
    /// isso emissor e audiência não são conferidos. A separação entre sistemas é feita
    /// pelo filtro de <c>SGId:ClientId</c> sobre a claim <c>Sistemas</c>.
    /// <para>
    /// A aplicação continua responsável por chamar <c>UseAuthentication</c> e
    /// <c>UseAuthorization</c>, nessa ordem, e por registrar suas policies.
    /// </para>
    /// </remarks>
    /// <exception cref="InvalidOperationException">A configuração está incompleta ou inválida.</exception>
    public static AuthenticationBuilder AddSGIdAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<SGIdAuthenticationOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var sgid = services.AddSGIdConfiguration(configuration, SGIdRequirements.TokenValidation);
        services.TryAddSingleton<SGIdAuthenticationMarker>();

        var behavior = services.AddOptions<SGIdAuthenticationOptions>();
        if (configure is not null)
            behavior.Configure(configure);

        // Vive pelo tempo da aplicação: é a chave com que todo token é conferido.
        var signingKey = new RsaSecurityKey(SGIdConfiguration.ImportPublicKey(sgid.PublicKey));

        return services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.SaveToken = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = false,
                    ValidateAudience = false,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    RequireExpirationTime = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    IssuerSigningKey = signingKey,
                    ClockSkew = TimeSpan.FromSeconds(sgid.ClockSkewSeconds),
                };

                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context => ReadSessionCookie(context, sgid),
                    OnAuthenticationFailed = LogFailure,
                    OnTokenValidated = context => ProjectUser(context, sgid),
                    OnChallenge = WriteUnauthorized,
                    OnForbidden = WriteForbidden,
                };
            });
    }

    private static Task ReadSessionCookie(MessageReceivedContext context, SGIdOptions sgid)
    {
        var behavior = context.HttpContext.RequestServices
            .GetRequiredService<IOptions<SGIdAuthenticationOptions>>().Value;

        if (!behavior.AcceptSessionCookie)
            return Task.CompletedTask;

        // O header, quando presente, prevalece: é o caminho de integrações e de testes.
        // Este evento roda antes de o handler ler o header, então a conferência é explícita.
        var authorization = context.Request.Headers.Authorization.ToString();
        if (authorization.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return Task.CompletedTask;

        if (context.Request.Cookies.TryGetValue(sgid.Session.CookieName, out var fromCookie)
            && !string.IsNullOrWhiteSpace(fromCookie))
        {
            context.Token = fromCookie;
        }

        return Task.CompletedTask;
    }

    private static Task LogFailure(AuthenticationFailedContext context)
    {
        var logger = context.HttpContext.RequestServices
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger(LogCategory);

        // Só a categoria: nunca o token nem a mensagem da exceção, que pode conter trechos dele.
        logger.LogWarning(
            "Falha na validação do token SGId: {FailureType}",
            context.Exception.GetType().Name);

        return Task.CompletedTask;
    }

    private static async Task ProjectUser(TokenValidatedContext context, SGIdOptions sgid)
    {
        if (context.Principal?.Identity is not ClaimsIdentity identity)
            return;

        var sistemas = identity.FindAll(SGIdClaimTypes.Sistemas).Select(claim => claim.Value);

        foreach (var role in SGIdRoles.Extract(sistemas, sgid.ClientId))
            AddOnce(identity, ClaimTypes.Role, role);

        Copy(identity, SGIdClaimTypes.Email, ClaimTypes.Email);
        Copy(identity, SGIdClaimTypes.Nome, ClaimTypes.Name);

        var behavior = context.HttpContext.RequestServices
            .GetRequiredService<IOptions<SGIdAuthenticationOptions>>().Value;

        if (behavior.OnUserResolved is not null)
            await behavior.OnUserResolved(context, identity);
    }

    private static Task WriteUnauthorized(JwtBearerChallengeContext context)
    {
        // Sem isto o 401 sai com corpo vazio.
        context.HandleResponse();

        if (context.Response.HasStarted)
            return Task.CompletedTask;

        context.Response.Headers.WWWAuthenticate = JwtBearerDefaults.AuthenticationScheme;

        return WriteError(
            context.HttpContext,
            StatusCodes.Status401Unauthorized,
            "Acesso não autorizado",
            "Acesso Não Autorizado",
            "Token ausente ou inválido. Faça login e envie um token válido.");
    }

    private static Task WriteForbidden(ForbiddenContext context)
    {
        if (context.Response.HasStarted)
            return Task.CompletedTask;

        return WriteError(
            context.HttpContext,
            StatusCodes.Status403Forbidden,
            "Acesso proibido",
            "Acesso Proibido",
            "Você não tem permissão para acessar este recurso.");
    }

    private static Task WriteError(HttpContext http, int status, string titulo, string tipo, string detalhes)
    {
        http.Response.StatusCode = status;
        http.Response.ContentType = "application/json; charset=utf-8";

        var body = new SGIdErrorResponse(
            titulo, status, tipo, detalhes, $"{http.Request.Method} {http.Request.Path}");

        return http.Response.WriteAsync(JsonSerializer.Serialize(body, JsonOptions));
    }

    private static void Copy(ClaimsIdentity identity, string from, string to)
    {
        var value = identity.FindFirst(from)?.Value;

        if (!string.IsNullOrWhiteSpace(value))
            AddOnce(identity, to, value);
    }

    private static void AddOnce(ClaimsIdentity identity, string type, string value)
    {
        if (!identity.HasClaim(type, value))
            identity.AddClaim(new Claim(type, value));
    }
}

/// <summary>Indica que <c>AddSGIdAuthentication</c> foi chamado.</summary>
internal sealed class SGIdAuthenticationMarker;
