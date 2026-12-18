using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace T2M.SGId.Client;

/// <summary>
/// Acrescenta o token de sistema do SGId às requisições e o renova uma vez quando o
/// provedor o rejeita.
/// </summary>
public sealed class SGIdClientCredentialsHandler(ISGIdTokenProvider tokenProvider) : DelegatingHandler
{
    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await tokenProvider.GetTokenAsync(cancellationToken);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await base.SendAsync(request, cancellationToken);

        // Um 401 pode ser só um token que venceu no caminho ou uma troca de chave no SGId.
        // Repetir vale apenas para requisição sem corpo, que pode ser reenviada com segurança.
        if (response.StatusCode != HttpStatusCode.Unauthorized || request.Content is not null)
            return response;

        tokenProvider.Invalidate(token);
        var renewed = await tokenProvider.GetTokenAsync(cancellationToken);

        response.Dispose();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", renewed);

        return await base.SendAsync(request, cancellationToken);
    }
}

/// <summary>Chamada GET a uma API de integração, com os erros traduzidos.</summary>
internal static class IntegrationHttp
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static bool IsTransportFailure(Exception exception, CancellationToken cancellationToken) =>
        exception is HttpRequestException
        || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    /// <summary>
    /// Faz o GET e desserializa a resposta. Devolve <c>default</c> em 404 quando
    /// <paramref name="notFoundAsDefault"/> é verdadeiro.
    /// </summary>
    /// <param name="http">Cliente já com o handler de token.</param>
    /// <param name="url">URL completa.</param>
    /// <param name="provider">Nome do provedor para as mensagens: "DataCore" ou "SGId".</param>
    /// <param name="requiredRole">Role que o provedor exige nesta rota.</param>
    /// <param name="notFoundAsDefault">Trata 404 como ausência do recurso, e não como erro.</param>
    /// <param name="logger">Log da chamada.</param>
    /// <param name="cancellationToken">Cancelamento.</param>
    public static async Task<T?> GetAsync<T>(
        HttpClient http,
        string url,
        string provider,
        string requiredRole,
        bool notFoundAsDefault,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage response;

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            response = await http.SendAsync(request, cancellationToken);
        }
        catch (Exception exception) when (IsTransportFailure(exception, cancellationToken))
        {
            logger.LogWarning(exception, "[{Provider}] Falha de rede ou tempo esgotado em GET {Url}", provider, url);

            throw new SGIdIntegrationException(
                SGIdIntegrationFailure.Unavailable,
                $"Não foi possível alcançar o {provider} em {url}.",
                url,
                innerException: exception);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound && notFoundAsDefault)
                return default;

            if (!response.IsSuccessStatusCode)
            {
                var failure = Describe(response.StatusCode, provider, url, requiredRole);
                logger.LogWarning("[{Provider}] {Mensagem}", provider, failure.Message);
                throw failure;
            }

            try
            {
                var payload = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken);

                return payload ?? throw InvalidBody(provider, url, null);
            }
            catch (JsonException exception)
            {
                throw InvalidBody(provider, url, exception);
            }
        }
    }

    private static SGIdIntegrationException Describe(
        HttpStatusCode status, string provider, string url, string requiredRole) => status switch
    {
        // 401: o provedor não aceitou o token (assinatura, expiração ou chave divergente).
        HttpStatusCode.Unauthorized => new SGIdIntegrationException(
            SGIdIntegrationFailure.Unauthorized,
            $"O {provider} rejeitou o token de sistema (401) em {url}. " +
            $"Verifique se a PublicKey configurada no {provider} é a do SGId que emitiu o token.",
            url,
            status),

        // 403: o token foi aceito e o acesso negado. No DataCore, uma rota inexistente cai
        // na FallbackPolicy e também responde 403; por isso a URL vem primeiro na lista.
        HttpStatusCode.Forbidden => new SGIdIntegrationException(
            SGIdIntegrationFailure.Forbidden,
            $"O {provider} negou o acesso (403) em {url}. Confira nesta ordem: " +
            "(1) se a URL está correta, porque rota inexistente também pode responder 403; " +
            $"(2) a concessão da role {requiredRole} a este sistema no SGId; " +
            $"(3) se o ClientId configurado no {provider} é o mesmo da claim Sistemas do token.",
            url,
            status),

        _ => new SGIdIntegrationException(
            (int)status >= 500 ? SGIdIntegrationFailure.Unavailable : SGIdIntegrationFailure.UnexpectedResponse,
            $"O {provider} respondeu {(int)status} em {url}.",
            url,
            status),
    };

    private static SGIdIntegrationException InvalidBody(string provider, string url, Exception? inner) => new(
        SGIdIntegrationFailure.UnexpectedResponse,
        $"O {provider} respondeu em {url} com um corpo fora do formato esperado.",
        url,
        HttpStatusCode.OK,
        inner);
}
