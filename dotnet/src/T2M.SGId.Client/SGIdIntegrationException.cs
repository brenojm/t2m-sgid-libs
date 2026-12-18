using System.Net;

namespace T2M.SGId.Client;

/// <summary>Por que uma chamada entre sistemas falhou.</summary>
public enum SGIdIntegrationFailure
{
    /// <summary>Falha de rede, tempo esgotado ou erro 5xx: o outro lado não respondeu.</summary>
    Unavailable,

    /// <summary>O SGId recusou o <c>ClientId</c>/<c>ClientSecret</c> ao emitir o token.</summary>
    InvalidCredentials,

    /// <summary>O provedor rejeitou o token (401).</summary>
    Unauthorized,

    /// <summary>O provedor aceitou o token e negou o acesso (403).</summary>
    Forbidden,

    /// <summary>O provedor respondeu com um status ou um corpo que não era esperado.</summary>
    UnexpectedResponse,
}

/// <summary>
/// Falha ao falar com o SGId ou com o DataCore em uma integração entre sistemas.
/// </summary>
/// <remarks>
/// A mensagem é escrita para quem opera o sistema, com a URL e o que conferir. Não é texto
/// para exibir ao usuário final.
/// </remarks>
public class SGIdIntegrationException : Exception
{
    /// <summary>Cria a exceção.</summary>
    public SGIdIntegrationException(
        SGIdIntegrationFailure failure,
        string message,
        string url,
        HttpStatusCode? statusCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Failure = failure;
        Url = url;
        StatusCode = statusCode;
    }

    /// <summary>Categoria da falha.</summary>
    public SGIdIntegrationFailure Failure { get; }

    /// <summary>URL chamada.</summary>
    public string Url { get; }

    /// <summary>Status devolvido, quando houve resposta.</summary>
    public HttpStatusCode? StatusCode { get; }
}
