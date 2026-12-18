using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using T2M.SGId;
using T2M.SGId.Authentication;
using T2M.SGId.Client;
using T2M.SGId.Login;

// Nos namespaces do ASP.NET Core de propósito: AddSGId e UseSGId aparecem no Program.cs
// sem nenhum "using".
namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>Registro do SGId numa API ASP.NET Core.</summary>
    public static class SGIdServiceCollectionExtensions
    {
        /// <summary>
        /// Registra tudo o que a API precisa para o SGId, conforme a configuração:
        /// </summary>
        /// <remarks>
        /// <list type="bullet">
        /// <item>validação do token (sempre);</item>
        /// <item>login de usuários com sessão em cookie e antiforgery global nos controllers
        /// (desligável com <see cref="SGIdSetup.Login"/>);</item>
        /// <item>CORS com credenciais para as origens de <c>Cors:AllowedOrigins</c>;</item>
        /// <item>token de sistema (M2M) e cliente do diretório do SGId, quando há
        /// <c>SGId:ClientSecret</c>;</item>
        /// <item><see cref="IDataCoreClient"/>, quando há <c>DataCore:BaseUrl</c>.</item>
        /// </list>
        /// Depois, chame <c>app.UseSGId()</c>.
        /// </remarks>
        /// <exception cref="InvalidOperationException">A configuração está incompleta ou inválida.</exception>
        public static IServiceCollection AddSGId(
            this IServiceCollection services,
            IConfiguration configuration,
            Action<SGIdSetup>? configure = null)
        {
            ArgumentNullException.ThrowIfNull(services);
            ArgumentNullException.ThrowIfNull(configuration);

            var setup = new SGIdSetup();
            configure?.Invoke(setup);

            services.AddSGIdAuthentication(configuration, options => options.OnUserResolved = setup.OnUserResolved);
            services.AddAuthorization();

            if (setup.Login)
            {
                services.AddSGIdLogin(configuration, options =>
                {
                    if (setup.CurrentUser is { } currentUser)
                        options.CurrentUserResponse = (http, user) => Task.FromResult(currentUser(http, user));
                });

                // Toda action que altera estado exige o token quando a credencial é o cookie.
                // Global para nenhuma action nova ficar sem proteção por esquecimento.
                services.Configure<MvcOptions>(options => options.Filters.Add<AutoValidateSGIdAntiforgeryAttribute>());
            }

            var sgid = SGIdConfiguration.Read(configuration).Options;

            if (setup.Login || !string.IsNullOrWhiteSpace(sgid.ClientSecret))
            {
                var clients = services.AddSGIdClient(configuration).AddSGIdDirectoryClient();

                if (!string.IsNullOrWhiteSpace(configuration[$"{DataCoreOptions.SectionName}:BaseUrl"]))
                    clients.AddDataCoreClient();
            }

            var origins = configuration.GetSection(SGIdSetupState.CorsSection).Get<string[]>()
                ?.Where(origin => !string.IsNullOrWhiteSpace(origin))
                .Select(origin => origin.Trim().TrimEnd('/'))
                .ToArray() ?? [];

            if (origins.Length > 0)
            {
                services.AddCors(options => options.AddPolicy(SGIdSetupState.CorsPolicy, policy => policy
                    .WithOrigins(origins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials()
                    .WithExposedHeaders(setup.ExposedHeaders)));
            }

            services.AddSingleton(new SGIdSetupState(setup.Login, origins.Length > 0));
            services.AddHostedService<SGIdStartupWarnings>();

            return services;
        }
    }
}

namespace Microsoft.AspNetCore.Builder
{
    /// <summary>Pipeline do SGId numa API ASP.NET Core.</summary>
    public static class SGIdApplicationBuilderExtensions
    {
        /// <summary>
        /// Liga CORS, autenticação e autorização, nessa ordem, e cria as rotas de login
        /// (<c>/api/auth/*</c> e <c>/api/antiforgery/token</c>).
        /// </summary>
        /// <remarks>
        /// Chame depois dos middlewares de erro e de HTTPS e antes de <c>MapControllers</c>.
        /// Substitui <c>UseCors</c>, <c>UseAuthentication</c> e <c>UseAuthorization</c>: não
        /// chame esses também.
        /// </remarks>
        /// <exception cref="InvalidOperationException"><c>AddSGId</c> não foi chamado.</exception>
        public static WebApplication UseSGId(this WebApplication app)
        {
            ArgumentNullException.ThrowIfNull(app);

            var state = app.Services.GetService<SGIdSetupState>()
                ?? throw new InvalidOperationException("Chame builder.Services.AddSGId(builder.Configuration) antes de app.UseSGId().");

            if (state.Cors)
                app.UseCors(SGIdSetupState.CorsPolicy);

            app.UseAuthentication();
            app.UseAuthorization();

            if (state.Login)
                app.MapSGIdLogin();

            return app;
        }
    }
}

namespace T2M.SGId
{
    /// <summary>O que <c>AddSGId</c> registrou, lido por <c>UseSGId</c>.</summary>
    internal sealed record SGIdSetupState(bool Login, bool Cors)
    {
        public const string CorsSection = "Cors:AllowedOrigins";
        public const string CorsPolicy = "T2M.SGId";
    }

    /// <summary>Avisos de configuração que não impedem a subida, mas costumam ser engano.</summary>
    internal sealed class SGIdStartupWarnings(
        SGIdSetupState state,
        IOptions<SGIdOptions> options,
        IHostEnvironment environment,
        ILoggerFactory loggerFactory) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (!state.Login)
                return Task.CompletedTask;

            var logger = loggerFactory.CreateLogger("T2M.SGId");
            var session = options.Value.Session;

            if (!session.HttpOnly)
                logger.LogWarning(
                    "Cookie de sessão '{Cookie}' está SEM HttpOnly: o token fica legível por JavaScript em " +
                    "qualquer página do domínio '{Domain}'. Só é aceitável na transição DEC-048.",
                    session.CookieName,
                    string.IsNullOrWhiteSpace(session.CookieDomain) ? "(host-only)" : session.CookieDomain);

            if (!session.Secure && !environment.IsDevelopment())
                logger.LogWarning(
                    "Cookie de sessão '{Cookie}' está SEM Secure fora de Development: ele trafega em http.",
                    session.CookieName);

            if (!state.Cors)
                logger.LogInformation(
                    "'{Section}' vazio: só um frontend servido pela mesma origem da API consegue usar o login.",
                    SGIdSetupState.CorsSection);

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
