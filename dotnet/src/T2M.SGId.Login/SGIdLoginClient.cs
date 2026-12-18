using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using T2M.SGId.Authentication;

namespace T2M.SGId.Login;

/// <summary>Cliente do fluxo de autenticação de usuário do SGId.</summary>
public interface ISGIdLoginClient
{
    /// <summary>Endereço do SGId para onde o navegador é enviado ao iniciar o login.</summary>
    Uri BuildLoginUrl(string state);

    /// <summary>Troca o código devolvido pelo SGId pelo token do usuário.</summary>
    /// <exception cref="SGIdLoginException">O SGId recusou o código ou não respondeu.</exception>
    Task<string> ExchangeCodeForTokenAsync(string code, CancellationToken cancellationToken = default);
}

/// <summary>Falha ao concluir o login, com mensagem que pode ser exibida ao usuário.</summary>
public class SGIdLoginException : Exception
{
    /// <summary>Cria a exceção.</summary>
    /// <param name="message">Mensagem para o usuário, sem detalhe interno.</param>
    /// <param name="upstreamUnavailable">O SGId não respondeu; não é erro do usuário.</param>
    /// <param name="innerException">Causa.</param>
    public SGIdLoginException(string message, bool upstreamUnavailable = false, Exception? innerException = null)
        : base(message, innerException)
    {
        UpstreamUnavailable = upstreamUnavailable;
    }

    /// <summary>Verdadeiro quando o SGId não respondeu ou respondeu com erro de servidor.</summary>
    public bool UpstreamUnavailable { get; }
}

/// <inheritdoc cref="ISGIdLoginClient" />
public sealed class SGIdLoginClient : ISGIdLoginClient
{
    internal const string ExchangePath = "api/Colaborador/login/getToken";

    private readonly HttpClient _http;
    private readonly SGIdOptions _options;
    private readonly ILogger<SGIdLoginClient> _logger;

    /// <summary>Cria o cliente.</summary>
    public SGIdLoginClient(HttpClient http, IOptions<SGIdOptions> options, ILogger<SGIdLoginClient> logger)
    {
        _http = http;
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public Uri BuildLoginUrl(string state)
    {
        // O SGId resolve o destino do retorno pela ReturnUrl cadastrada; não existe
        // parâmetro de redirect na requisição.
        var parameters = string.Join('&',
            $"client_id={Uri.EscapeDataString(_options.ClientId)}",
            $"state={Uri.EscapeDataString(state)}",
            "response_type=code");

        var builder = new UriBuilder(_options.LoginUrl);
        var existingQuery = builder.Query.TrimStart('?');

        builder.Query = string.IsNullOrEmpty(existingQuery) ? parameters : $"{existingQuery}&{parameters}";

        return builder.Uri;
    }

    /// <inheritdoc />
    public async Task<string> ExchangeCodeForTokenAsync(string code, CancellationToken cancellationToken = default)
    {
        var url = $"{_options.ApiBaseUrl}/{ExchangePath}";

        HttpResponseMessage response;

        try
        {
            response = await _http.PostAsJsonAsync(
                url, new ExchangeRequest(_options.ClientId, _options.ClientSecret, code), cancellationToken);
        }
        catch (Exception exception) when (
            exception is HttpRequestException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            // Só a categoria: a mensagem pode trazer detalhe de infraestrutura.
            _logger.LogError(
                "Falha de comunicação com o SGId na troca do código: {FailureType}", exception.GetType().Name);

            throw new SGIdLoginException(
                "Não foi possível concluir a autenticação agora. Tente novamente em instantes.",
                upstreamUnavailable: true,
                exception);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning("SGId recusou a troca do código com status {Status}.", (int)response.StatusCode);

                throw response.StatusCode switch
                {
                    HttpStatusCode.NotFound => new SGIdLoginException(
                        "O código de autenticação expirou ou já foi utilizado. Faça login novamente."),
                    HttpStatusCode.Unauthorized => new SGIdLoginException(
                        "Este sistema não foi reconhecido pelo SGId. Procure o suporte."),
                    HttpStatusCode.BadRequest => new SGIdLoginException(
                        "O código de autenticação recebido não é válido. Faça login novamente."),
                    _ => new SGIdLoginException(
                        "Não foi possível concluir a autenticação. Tente novamente.",
                        upstreamUnavailable: (int)response.StatusCode >= 500),
                };
            }

            ExchangeResponse? payload;

            try
            {
                payload = await response.Content.ReadFromJsonAsync<ExchangeResponse>(cancellationToken);
            }
            catch (JsonException)
            {
                payload = null;
            }

            if (payload is null || string.IsNullOrWhiteSpace(payload.AccessToken))
            {
                _logger.LogError("SGId respondeu sem token na troca do código.");

                throw new SGIdLoginException(
                    "Não foi possível concluir a autenticação. Tente novamente.", upstreamUnavailable: true);
            }

            return payload.AccessToken;
        }
    }

    private sealed record ExchangeRequest(
        [property: JsonPropertyName("clientId")] string ClientId,
        [property: JsonPropertyName("clientSecret")] string ClientSecret,
        [property: JsonPropertyName("accessCode")] string AccessCode);

    private sealed record ExchangeResponse(
        [property: JsonPropertyName("accessToken")] string? AccessToken);
}
