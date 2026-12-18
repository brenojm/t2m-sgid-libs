namespace T2M.SGId.Authentication;

/// <summary>
/// Configuração da integração com o SGId, lida da seção <c>SGId</c>.
/// </summary>
/// <remarks>
/// A mesma seção atende os três pacotes. Este pacote exige apenas
/// <see cref="ClientId"/> e <see cref="PublicKey"/>; as demais chaves são conferidas
/// pelos pacotes que as usam (<c>T2M.SGId.Login</c> e <c>T2M.SGId.Client</c>).
/// </remarks>
public class SGIdOptions
{
    /// <summary>Nome da seção de configuração.</summary>
    public const string SectionName = "SGId";

    /// <summary>
    /// <c>ClienteId</c> do sistema no SGId. Identifica o sistema ao pedir tokens e filtra
    /// as roles da claim <c>Sistemas</c>.
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Secret emitido no cadastro do sistema. Não é usado por este pacote.</summary>
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>
    /// Chave pública RSA do SGId em base64 (SubjectPublicKeyInfo). O cabeçalho PEM, se
    /// vier junto, é ignorado.
    /// </summary>
    public string PublicKey { get; set; } = string.Empty;

    /// <summary>
    /// Raiz da API do SGId, por exemplo <c>https://apisd.t2mlab.com/api.sgid-dev</c>.
    /// Não é usada por este pacote.
    /// </summary>
    public string ApiBaseUrl { get; set; } = string.Empty;

    /// <summary>Endereço do frontend do SGId. Não é usado por este pacote.</summary>
    public string LoginUrl { get; set; } = string.Empty;

    /// <summary>
    /// Tolerância, em segundos, ao conferir a expiração do token. Aceita de 0 a 300.
    /// </summary>
    public int ClockSkewSeconds { get; set; } = 30;

    /// <summary>Cookie de sessão usado quando o login é concluído no servidor.</summary>
    public SGIdSessionOptions Session { get; set; } = new();
}

/// <summary>
/// Cookie que carrega a sessão do usuário, lido da seção <c>SGId:Session</c>.
/// </summary>
public class SGIdSessionOptions
{
    /// <summary>Nome do cookie.</summary>
    public string CookieName { get; set; } = "t2m_sso";

    /// <summary>
    /// Domínio do cookie. Vazio gera cookie preso ao host; o domínio-pai
    /// (<c>.t2mlab.com</c>) compartilha a sessão entre os sistemas.
    /// </summary>
    public string? CookieDomain { get; set; }

    /// <summary>Exige HTTPS. Só deve ser desligado em desenvolvimento local.</summary>
    public bool Secure { get; set; } = true;

    /// <summary>Mantém o cookie fora do alcance do JavaScript.</summary>
    public bool HttpOnly { get; set; } = true;
}
