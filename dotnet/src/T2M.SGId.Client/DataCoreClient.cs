using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace T2M.SGId.Client;

/// <summary>Configuração do consumo do DataCore, lida da seção <c>DataCore</c>.</summary>
public class DataCoreOptions
{
    /// <summary>Nome da seção de configuração.</summary>
    public const string SectionName = "DataCore";

    /// <summary>
    /// Raiz do DataCore, sem o prefixo <c>/api</c>. Exemplo:
    /// <c>https://apisd.t2mlab.com/api.datacore-dev</c>.
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>
    /// Por quantos minutos a lista de usuários fica em cache. Zero desliga o cache.
    /// </summary>
    public int CacheMinutes { get; set; } = 10;
}

/// <summary>Roles que o DataCore exige em cada rota de integração.</summary>
public static class DataCoreRoles
{
    /// <summary><c>GET integracoes/usuarios</c>.</summary>
    public const string UsuariosRead = "DATACORE_SYS_USUARIOS_READ";

    /// <summary><c>GET integracoes/usuarios/cargos</c>.</summary>
    public const string UsuariosCargosRead = "DATACORE_SYS_USUARIOS_CARGOS_READ";

    /// <summary><c>GET integracoes/usuarios/cargos/por-email</c>.</summary>
    public const string UsuarioCargoRead = "DATACORE_SYS_USUARIO_CARGO_READ";

    /// <summary><c>GET integracoes/clientes</c>.</summary>
    public const string ClientesRead = "DATACORE_SYS_CLIENTES_READ";

    /// <summary><c>GET integracoes/cargos</c>.</summary>
    public const string CargosRead = "DATACORE_SYS_CARGOS_READ";
}

/// <summary>Colaborador como o DataCore o expõe para integração.</summary>
public sealed record DataCoreUsuario
{
    /// <summary>Nome completo.</summary>
    public string Nome { get; init; } = string.Empty;

    /// <summary>E-mail corporativo; na falta dele, o pessoal. Pode ser nulo.</summary>
    public string? Email { get; init; }

    /// <summary>Matrícula. Pode ser nula.</summary>
    public string? Matricula { get; init; }
}

/// <summary>Cargo e nível de um colaborador.</summary>
public sealed record DataCoreUsuarioCargo
{
    /// <summary>E-mail do colaborador.</summary>
    public string? Email { get; init; }

    /// <summary>Nome do cargo. Nulo quando o colaborador não tem dados contratuais.</summary>
    public string? Cargo { get; init; }

    /// <summary>Descrição do nível.</summary>
    public string? Nivel { get; init; }
}

/// <summary>Cliente ativo, com seus contratos ativos.</summary>
public sealed record DataCoreCliente
{
    /// <summary>Nome do cliente. É a chave natural: a API não expõe identificador.</summary>
    public string Nome { get; init; } = string.Empty;

    /// <summary>Contratos ativos do cliente.</summary>
    public IReadOnlyList<DataCoreContrato> Contratos { get; init; } = [];
}

/// <summary>Contrato de um cliente.</summary>
public sealed record DataCoreContrato
{
    /// <summary>Nome do contrato, único dentro do cliente.</summary>
    public string Nome { get; init; } = string.Empty;

    /// <summary>Descrição livre.</summary>
    public string? Descricao { get; init; }

    /// <summary>Início da vigência.</summary>
    public DateTime? DataInicio { get; init; }

    /// <summary>Fim da vigência.</summary>
    public DateTime? DataFim { get; init; }

    /// <summary>Gestores do contrato.</summary>
    public IReadOnlyList<DataCoreGestor> Gestores { get; init; } = [];
}

/// <summary>Gestor de um contrato.</summary>
public sealed record DataCoreGestor
{
    /// <summary>Nome do gestor.</summary>
    public string Nome { get; init; } = string.Empty;

    /// <summary>E-mail corporativo do gestor.</summary>
    public string? Email { get; init; }
}

/// <summary>Cargo ativo, com seus níveis ativos.</summary>
public sealed record DataCoreCargo
{
    /// <summary>Nome do cargo.</summary>
    public string Nome { get; init; } = string.Empty;

    /// <summary>Níveis do cargo.</summary>
    public IReadOnlyList<DataCoreNivel> Niveis { get; init; } = [];
}

/// <summary>Nível de um cargo.</summary>
public sealed record DataCoreNivel
{
    /// <summary>Descrição do nível.</summary>
    public string Descricao { get; init; } = string.Empty;
}

/// <summary>APIs de integração do DataCore (<c>api/v1/integracoes/*</c>).</summary>
/// <remarks>
/// Todas as chamadas levam o token de sistema do SGId e lançam
/// <see cref="SGIdIntegrationException"/> quando falham.
/// </remarks>
public interface IDataCoreClient
{
    /// <summary>Todos os colaboradores. Exige <see cref="DataCoreRoles.UsuariosRead"/>.</summary>
    /// <remarks>
    /// O resultado fica em cache por <c>DataCore:CacheMinutes</c>. Colaboradores
    /// desativados vêm na lista sem indicação.
    /// </remarks>
    Task<IReadOnlyList<DataCoreUsuario>> GetUsuariosAsync(CancellationToken cancellationToken = default);

    /// <summary>Cargo e nível de cada colaborador. Exige <see cref="DataCoreRoles.UsuariosCargosRead"/>.</summary>
    Task<IReadOnlyList<DataCoreUsuarioCargo>> GetUsuariosCargosAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Cargo e nível do colaborador com o e-mail informado, ou <c>null</c> se não existir.
    /// Exige <see cref="DataCoreRoles.UsuarioCargoRead"/>.
    /// </summary>
    Task<DataCoreUsuarioCargo?> GetCargoPorEmailAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>Clientes ativos, com contratos e gestores. Exige <see cref="DataCoreRoles.ClientesRead"/>.</summary>
    Task<IReadOnlyList<DataCoreCliente>> GetClientesAsync(CancellationToken cancellationToken = default);

    /// <summary>Cargos ativos e seus níveis. Exige <see cref="DataCoreRoles.CargosRead"/>.</summary>
    Task<IReadOnlyList<DataCoreCargo>> GetCargosAsync(CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IDataCoreClient" />
public sealed class DataCoreClient : IDataCoreClient
{
    internal const string UsuariosPath = "api/v1/integracoes/usuarios";
    internal const string UsuariosCargosPath = "api/v1/integracoes/usuarios/cargos";
    internal const string CargoPorEmailPath = "api/v1/integracoes/usuarios/cargos/por-email";
    internal const string ClientesPath = "api/v1/integracoes/clientes";
    internal const string CargosPath = "api/v1/integracoes/cargos";

    private const string Provider = "DataCore";
    private const string UsuariosCacheKey = "T2M.SGId.Client:DataCore:usuarios";

    private readonly HttpClient _http;
    private readonly IMemoryCache _cache;
    private readonly DataCoreOptions _options;
    private readonly ILogger<DataCoreClient> _logger;

    /// <summary>Cria o cliente. O <paramref name="http"/> já vem com o handler de token.</summary>
    public DataCoreClient(
        HttpClient http, IMemoryCache cache, IOptions<DataCoreOptions> options, ILogger<DataCoreClient> logger)
    {
        _http = http;
        _cache = cache;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<DataCoreUsuario>> GetUsuariosAsync(CancellationToken cancellationToken = default)
    {
        if (_options.CacheMinutes <= 0)
            return await GetListAsync<DataCoreUsuario>(UsuariosPath, DataCoreRoles.UsuariosRead, cancellationToken);

        if (_cache.TryGetValue(UsuariosCacheKey, out IReadOnlyList<DataCoreUsuario>? cached) && cached is not null)
            return cached;

        var usuarios = await GetListAsync<DataCoreUsuario>(UsuariosPath, DataCoreRoles.UsuariosRead, cancellationToken);

        _cache.Set(UsuariosCacheKey, usuarios, TimeSpan.FromMinutes(_options.CacheMinutes));

        return usuarios;
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataCoreUsuarioCargo>> GetUsuariosCargosAsync(CancellationToken cancellationToken = default) =>
        GetListAsync<DataCoreUsuarioCargo>(UsuariosCargosPath, DataCoreRoles.UsuariosCargosRead, cancellationToken);

    /// <inheritdoc />
    public Task<DataCoreUsuarioCargo?> GetCargoPorEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        return IntegrationHttp.GetAsync<DataCoreUsuarioCargo>(
            _http,
            $"{Url(CargoPorEmailPath)}?email={Uri.EscapeDataString(email.Trim())}",
            Provider,
            DataCoreRoles.UsuarioCargoRead,
            notFoundAsDefault: true,
            _logger,
            cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<DataCoreCliente>> GetClientesAsync(CancellationToken cancellationToken = default) =>
        GetListAsync<DataCoreCliente>(ClientesPath, DataCoreRoles.ClientesRead, cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<DataCoreCargo>> GetCargosAsync(CancellationToken cancellationToken = default) =>
        GetListAsync<DataCoreCargo>(CargosPath, DataCoreRoles.CargosRead, cancellationToken);

    private async Task<IReadOnlyList<T>> GetListAsync<T>(string path, string role, CancellationToken cancellationToken)
    {
        var items = await IntegrationHttp.GetAsync<List<T>>(
            _http, Url(path), Provider, role, notFoundAsDefault: false, _logger, cancellationToken);

        return items!;
    }

    // BaseUrl costuma ter um prefixo de caminho (/api.datacore-dev); por isso a URL é
    // montada por concatenação, e não como caminho relativo de um Uri base.
    private string Url(string path) => $"{_options.BaseUrl}/{path}";
}
