using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using T2M.SGId.Authentication;

namespace T2M.SGId.Client;

/// <summary>Token de sistema do SGId, obtido por <c>client_credentials</c>.</summary>
public interface ISGIdTokenProvider
{
    /// <summary>Devolve um token válido, emitindo um novo só quando o atual está para vencer.</summary>
    /// <exception cref="SGIdIntegrationException">O SGId recusou as credenciais ou não respondeu.</exception>
    Task<string> GetTokenAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Descarta <paramref name="token"/> do cache, se ainda for o atual. Use quando um
    /// provedor o rejeitar com 401.
    /// </summary>
    void Invalidate(string token);
}

/// <summary>
/// Obtém o token em <c>POST {SGId:ApiBaseUrl}/api/token</c> e o reutiliza enquanto vale.
/// </summary>
/// <remarks>
/// Registrado como singleton: o cache é estado de instância. O semáforo evita que várias
/// chamadas simultâneas percebam o vencimento juntas e disparem uma rajada de emissões.
/// </remarks>
public sealed class SGIdTokenProvider : ISGIdTokenProvider, IDisposable
{
    /// <summary>Nome do <see cref="HttpClient"/> usado para falar com o SGId.</summary>
    public const string HttpClientName = "T2M.SGId.Token";

    internal const string TokenPath = "api/token";

    /// <summary>Margem para não usar um token que vence durante a chamada seguinte.</summary>
    private static readonly TimeSpan RenewalMargin = TimeSpan.FromSeconds(60);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SGIdOptions _options;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    private volatile CachedToken? _cached;

    /// <summary>Cria o provedor.</summary>
    public SGIdTokenProvider(IHttpClientFactory httpClientFactory, IOptions<SGIdOptions> options, TimeProvider time)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<string> GetTokenAsync(CancellationToken cancellationToken = default)
    {
        if (Current() is { } valid)
            return valid;

        await _semaphore.WaitAsync(cancellationToken);

        try
        {
            // Quem esperou no semáforo pode já encontrar o token que o primeiro buscou.
            if (Current() is { } fetchedMeanwhile)
                return fetchedMeanwhile;

            var cached = await RequestAsync(cancellationToken);
            _cached = cached;

            return cached.Value;
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <inheritdoc />
    public void Invalidate(string token)
    {
        var cached = _cached;

        if (cached is not null && string.Equals(cached.Value, token, StringComparison.Ordinal))
            _cached = null;
    }

    /// <inheritdoc />
    public void Dispose() => _semaphore.Dispose();

    private string? Current()
    {
        var cached = _cached;
        return cached is not null && _time.GetUtcNow() < cached.ExpiresAt ? cached.Value : null;
    }

    private async Task<CachedToken> RequestAsync(CancellationToken cancellationToken)
    {
        var url = $"{_options.ApiBaseUrl}/{TokenPath}";

        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = _options.ClientId,
            ["client_secret"] = _options.ClientSecret,
        });

        HttpResponseMessage response;

        try
        {
            using var client = _httpClientFactory.CreateClient(HttpClientName);
            response = await client.PostAsync(url, content, cancellationToken);
        }
        catch (Exception exception) when (IntegrationHttp.IsTransportFailure(exception, cancellationToken))
        {
            throw new SGIdIntegrationException(
                SGIdIntegrationFailure.Unavailable,
                $"Não foi possível alcançar o SGId em {url} para emitir o token de sistema.",
                url,
                innerException: exception);
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized)
                throw new SGIdIntegrationException(
                    SGIdIntegrationFailure.InvalidCredentials,
                    $"O SGId recusou as credenciais do sistema ({(int)response.StatusCode}) em {url}. " +
                    "Verifique SGId:ClientId e SGId:ClientSecret, e se o sistema está ativo no SGId.",
                    url,
                    response.StatusCode);

            if (!response.IsSuccessStatusCode)
                throw new SGIdIntegrationException(
                    (int)response.StatusCode >= 500
                        ? SGIdIntegrationFailure.Unavailable
                        : SGIdIntegrationFailure.UnexpectedResponse,
                    $"O SGId respondeu {(int)response.StatusCode} em {url} ao emitir o token de sistema.",
                    url,
                    response.StatusCode);

            TokenResponse? token;

            try
            {
                token = await response.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken);
            }
            catch (JsonException exception)
            {
                throw InvalidBody(url, exception);
            }

            if (token is null || string.IsNullOrWhiteSpace(token.AccessToken))
                throw InvalidBody(url, null);

            var lifetime = TimeSpan.FromSeconds(Math.Max(token.ExpiresIn, 0)) - RenewalMargin;

            return new CachedToken(
                token.AccessToken,
                _time.GetUtcNow() + (lifetime > TimeSpan.Zero ? lifetime : TimeSpan.Zero));
        }
    }

    private static SGIdIntegrationException InvalidBody(string url, Exception? inner) => new(
        SGIdIntegrationFailure.UnexpectedResponse,
        $"O SGId respondeu em {url} sem um access_token utilizável.",
        url,
        HttpStatusCode.OK,
        inner);

    private sealed record CachedToken(string Value, DateTimeOffset ExpiresAt);

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);
}
