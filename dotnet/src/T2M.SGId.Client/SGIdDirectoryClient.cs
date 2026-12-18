using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using T2M.SGId.Authentication;

namespace T2M.SGId.Client;

/// <summary>API de integração do SGId (<c>api/v1/integracoes/*</c>).</summary>
public interface ISGIdDirectoryClient
{
    /// <summary>
    /// E-mails dos colaboradores que possuem <paramref name="role"/>, ou <c>null</c> quando
    /// a role não existe no SGId ou não está liberada para consulta.
    /// </summary>
    /// <remarks>Exige a role <see cref="SGIdDirectoryClient.RequiredRole"/> concedida a este sistema.</remarks>
    /// <exception cref="SGIdIntegrationException">A chamada falhou.</exception>
    Task<IReadOnlyList<string>?> GetEmailsPorRoleAsync(string role, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="ISGIdDirectoryClient" />
public sealed class SGIdDirectoryClient : ISGIdDirectoryClient
{
    /// <summary>Role que o SGId exige para a consulta de usuários por role.</summary>
    public const string RequiredRole = "SGID_SYS_USUARIOS_READ";

    internal const string UsuariosPath = "api/v1/integracoes/usuarios";

    private readonly HttpClient _http;
    private readonly SGIdOptions _options;
    private readonly ILogger<SGIdDirectoryClient> _logger;

    /// <summary>Cria o cliente. O <paramref name="http"/> já vem com o handler de token.</summary>
    public SGIdDirectoryClient(HttpClient http, IOptions<SGIdOptions> options, ILogger<SGIdDirectoryClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>?> GetEmailsPorRoleAsync(
        string role, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        return await IntegrationHttp.GetAsync<List<string>>(
            _http,
            $"{_options.ApiBaseUrl}/{UsuariosPath}?role={Uri.EscapeDataString(role.Trim())}",
            "SGId",
            RequiredRole,
            notFoundAsDefault: true,
            _logger,
            cancellationToken);
    }
}
