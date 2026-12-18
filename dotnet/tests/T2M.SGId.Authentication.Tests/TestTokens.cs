using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace T2M.SGId.Authentication.Tests;

/// <summary>
/// Emite tokens no formato do SGId: RS256, sem <c>iss</c> e sem <c>aud</c>, roles na
/// claim <c>Sistemas</c>.
/// </summary>
internal static class TestTokens
{
    public const string SystemId = "ec2f49bf-b05a-4ca7-aca6-e60126b2a208";
    public const string OtherSystemId = "11111111-2222-3333-4444-555555555555";

    // A chave é gerada já na inicialização estática. RSA.Create(2048) no Windows gera a
    // chave no primeiro uso, e testes em paralelo disputavam essa geração: um assinava com
    // uma chave e a API era configurada com a pública de outra.
    private static readonly RSA Rsa = CreateKey();
    private static readonly RSA ForeignRsa = CreateKey();

    private static RSA CreateKey()
    {
        var rsa = RSA.Create(2048);
        rsa.ExportParameters(false);
        return rsa;
    }

    public static string PublicKeyBase64 => Convert.ToBase64String(Rsa.ExportSubjectPublicKeyInfo());

    public static string PublicKeyPem => Rsa.ExportSubjectPublicKeyInfoPem();

    public static string User(
        IEnumerable<string> roles,
        string systemId = SystemId,
        DateTime? expiresAtUtc = null,
        string? matricula = "0088-000129") =>
        Write(
            new SigningCredentials(new RsaSecurityKey(Rsa), SecurityAlgorithms.RsaSha256),
            UserClaims(systemId, roles, matricula),
            expiresAtUtc);

    /// <summary>Token de usuário com roles em mais de um sistema.</summary>
    public static string UserInSystems(params (string SystemId, string[] Roles)[] sistemas)
    {
        var claims = new List<Claim>
        {
            new(SGIdClaimTypes.UsuarioId, "42"),
            new(SGIdClaimTypes.Email, "colaborador@t2mlab.com"),
            new(SGIdClaimTypes.Nome, "Colaborador de Teste"),
        };

        claims.AddRange(sistemas.Select(s => new Claim(SGIdClaimTypes.Sistemas, $"{s.SystemId}:{string.Join(",", s.Roles)}")));

        return Write(new SigningCredentials(new RsaSecurityKey(Rsa), SecurityAlgorithms.RsaSha256), claims, null);
    }

    /// <summary>Token de sistema, como o emitido em <c>client_credentials</c>.</summary>
    public static string Client(IEnumerable<string> roles, string systemId = SystemId) =>
        Write(
            new SigningCredentials(new RsaSecurityKey(Rsa), SecurityAlgorithms.RsaSha256),
            [
                new Claim("sub", OtherSystemId),
                new Claim("client_id", OtherSystemId),
                new Claim(SGIdClaimTypes.Nome, "Sistema Consumidor"),
                new Claim(SGIdClaimTypes.TokenUse, SGIdClaimTypes.TokenUseClient),
                new Claim(SGIdClaimTypes.Sistemas, $"{systemId}:{string.Join(",", roles)}"),
            ],
            null);

    /// <summary>Bem formado, mas assinado por uma chave que a API não conhece.</summary>
    public static string SignedByForeignKey(IEnumerable<string> roles) =>
        Write(
            new SigningCredentials(new RsaSecurityKey(ForeignRsa), SecurityAlgorithms.RsaSha256),
            UserClaims(SystemId, roles, null),
            null);

    /// <summary>Assinado com HMAC usando a chave pública como segredo (confusão de algoritmo).</summary>
    public static string SignedWithHmac(IEnumerable<string> roles) =>
        Write(
            new SigningCredentials(
                new SymmetricSecurityKey(Rsa.ExportSubjectPublicKeyInfo()), SecurityAlgorithms.HmacSha256),
            UserClaims(SystemId, roles, null),
            null);

    /// <summary>Sem assinatura (<c>alg: none</c>).</summary>
    public static string Unsigned(IEnumerable<string> roles)
    {
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        var exp = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var payload = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(
            $$"""{"Email":"colaborador@t2mlab.com","Sistemas":"{{SystemId}}:{{string.Join(",", roles)}}","exp":{{exp}}}"""));

        return $"{header}.{payload}.";
    }

    private static List<Claim> UserClaims(string systemId, IEnumerable<string> roles, string? matricula)
    {
        var claims = new List<Claim>
        {
            new(SGIdClaimTypes.UsuarioId, "42"),
            new(SGIdClaimTypes.Email, "colaborador@t2mlab.com"),
            new(SGIdClaimTypes.Nome, "Colaborador de Teste"),
            new(SGIdClaimTypes.Sistemas, $"{systemId}:{string.Join(",", roles)}"),
        };

        if (matricula is not null)
            claims.Add(new Claim(SGIdClaimTypes.Matricula, matricula));

        return claims;
    }

    private static string Write(SigningCredentials credentials, IEnumerable<Claim> claims, DateTime? expiresAtUtc)
    {
        var expires = expiresAtUtc ?? DateTime.UtcNow.AddHours(1);

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            // Precisa preceder Expires, inclusive no token que já nasce vencido.
            NotBefore = DateTime.UtcNow < expires ? DateTime.UtcNow.AddMinutes(-1) : expires.AddMinutes(-5),
            Expires = expires,
            SigningCredentials = credentials,
        });
    }
}
