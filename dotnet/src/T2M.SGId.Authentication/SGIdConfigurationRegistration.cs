using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace T2M.SGId.Authentication;

/// <summary>
/// Registro da configuração do SGId, compartilhado pelos pacotes <c>T2M.SGId.*</c>.
/// </summary>
public static class SGIdConfigurationRegistration
{
    /// <summary>
    /// Confere a configuração para <paramref name="requirements"/>, publica
    /// <see cref="SGIdOptions"/> para injeção e agenda os avisos de chaves obsoletas.
    /// </summary>
    /// <remarks>
    /// Cada pacote chama este método com o que precisa. As opções injetadas atendem à
    /// soma dos pedidos, seja qual for a ordem das chamadas, e avisos repetidos saem uma
    /// vez só no log.
    /// </remarks>
    /// <returns>As opções já conferidas para <paramref name="requirements"/>.</returns>
    /// <exception cref="InvalidOperationException">A configuração está incompleta ou inválida.</exception>
    public static SGIdOptions AddSGIdConfiguration(
        this IServiceCollection services, IConfiguration configuration, SGIdRequirements requirements)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Lido já, para a aplicação não subir com configuração incompleta.
        var result = SGIdConfiguration.Read(configuration, requirements);

        services.Configure<Registered>(registered =>
        {
            registered.Requirements |= requirements;

            foreach (var warning in result.Warnings)
                registered.Warnings.Add(warning);
        });

        // Resolvido depois que todos os pacotes se registraram: só então se sabe a soma do
        // que foi pedido, e as chaves antigas de cada pacote entram na leitura.
        services.TryAddSingleton<IOptions<SGIdOptions>>(provider => Options.Create(
            SGIdConfiguration.Read(
                configuration, provider.GetRequiredService<IOptions<Registered>>().Value.Requirements).Options));

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, WarningLogger>());

        return result.Options;
    }

    internal sealed class Registered
    {
        public SGIdRequirements Requirements { get; set; }

        public HashSet<string> Warnings { get; } = new(StringComparer.Ordinal);
    }

    private sealed class WarningLogger(IOptions<Registered> registered, ILoggerFactory loggerFactory) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            var logger = loggerFactory.CreateLogger("T2M.SGId.Configuration");

            foreach (var warning in registered.Value.Warnings)
                logger.LogWarning("{Aviso}", warning);

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
