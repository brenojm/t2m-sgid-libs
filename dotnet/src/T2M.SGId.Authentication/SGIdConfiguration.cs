using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace T2M.SGId.Authentication;

/// <summary>O que cada pacote exige da seção <c>SGId</c>.</summary>
[Flags]
public enum SGIdRequirements
{
    /// <summary>Apenas <c>ClientId</c>, exigido sempre.</summary>
    None = 0,

    /// <summary>Validar tokens: exige <c>PublicKey</c>.</summary>
    TokenValidation = 1,

    /// <summary>Pedir token de sistema: exige <c>ClientSecret</c> e <c>ApiBaseUrl</c>.</summary>
    ClientCredentials = 2,

    /// <summary>Login no servidor: exige <c>ClientSecret</c>, <c>ApiBaseUrl</c> e <c>LoginUrl</c>.</summary>
    Login = 4,
}

/// <summary>
/// Lê e confere a configuração do SGId, aceitando os nomes de chave antigos.
/// </summary>
/// <remarks>
/// Os nomes antigos valem durante a série 1.x, sempre com aviso no log, e saem na 2.0.
/// </remarks>
public static class SGIdConfiguration
{
    private const int MaxClockSkewSeconds = 300;
    private const string Section = SGIdOptions.SectionName;

    private static readonly string[] LegacyClientIdKeys = ["JwtSettings:SystemId", "JwtSettings:SistemaId"];
    private const string LegacyPublicKeyKey = "JwtSettings:PublicKey";
    private const string LegacyClientSecretKey = "DataCore:ClientSecret";
    private const string LegacySessionSection = "Session";

    /// <summary>URLs antigas das quais a raiz da API do SGId pode ser deduzida.</summary>
    private static readonly (string Key, string Suffix)[] LegacyApiUrlKeys =
    [
        ("DataCore:TokenUrl", "/api/token"),
        ("SGId:TokenExchangeUrl", "/api/Colaborador/login/getToken"),
    ];

    /// <summary>
    /// Lê a configuração exigindo o necessário para validar tokens.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Falta uma chave obrigatória, um valor é inválido ou há valores em conflito.
    /// </exception>
    public static SGIdConfigurationResult Read(IConfiguration configuration) =>
        Read(configuration, SGIdRequirements.TokenValidation);

    /// <summary>
    /// Lê a seção <c>SGId</c>, completa com as chaves antigas e confere o que foi pedido em
    /// <paramref name="requirements"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Falta uma chave obrigatória, um valor é inválido ou há valores em conflito.
    /// </exception>
    public static SGIdConfigurationResult Read(IConfiguration configuration, SGIdRequirements requirements)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var warnings = new List<string>();
        var options = configuration.GetSection(Section).Get<SGIdOptions>() ?? new SGIdOptions();

        options.ClientId = ResolveClientId(configuration, options.ClientId, warnings);
        options.PublicKey = Fallback(configuration, options.PublicKey, LegacyPublicKeyKey, "PublicKey", warnings);
        options.LoginUrl = options.LoginUrl.Trim();

        // As chaves antigas de secret e de URL só são consultadas por quem precisa delas:
        // um backend que apenas valida tokens não deve receber aviso sobre o que não usa.
        var needsServerCall = requirements.HasFlag(SGIdRequirements.ClientCredentials)
            || requirements.HasFlag(SGIdRequirements.Login);

        if (needsServerCall)
        {
            options.ClientSecret = Fallback(configuration, options.ClientSecret, LegacyClientSecretKey, "ClientSecret", warnings);
            options.ApiBaseUrl = ResolveApiBaseUrl(configuration, options.ApiBaseUrl, warnings);
        }
        else
        {
            options.ApiBaseUrl = options.ApiBaseUrl.Trim().TrimEnd('/');
        }

        ResolveSession(configuration, options, warnings);

        if (options.ClockSkewSeconds is < 0 or > MaxClockSkewSeconds)
            throw new InvalidOperationException(
                $"'{Section}:ClockSkewSeconds' deve ficar entre 0 e {MaxClockSkewSeconds}.");

        if (string.IsNullOrWhiteSpace(options.Session.CookieName))
            throw new InvalidOperationException($"'{Section}:Session:CookieName' não pode ser vazio.");

        if (requirements.HasFlag(SGIdRequirements.TokenValidation))
        {
            Require(options.PublicKey, "PublicKey", "Informe a chave pública RSA do SGId do ambiente.");

            // Confere a chave agora, para a aplicação não subir sem conseguir validar ninguém.
            using var rsa = ImportPublicKey(options.PublicKey);
        }

        if (needsServerCall)
        {
            Require(options.ClientSecret, "ClientSecret", "Use o secret emitido no cadastro do sistema no SGId.");
            Require(options.ApiBaseUrl, "ApiBaseUrl", "Informe a raiz da API do SGId do ambiente.");
            RequireAbsoluteUrl(options.ApiBaseUrl, "ApiBaseUrl");
        }

        if (requirements.HasFlag(SGIdRequirements.Login))
        {
            Require(options.LoginUrl, "LoginUrl", "Informe o endereço do frontend do SGId do ambiente.");
            RequireAbsoluteUrl(options.LoginUrl, "LoginUrl");
        }

        return new SGIdConfigurationResult(options, warnings);
    }

    /// <summary>
    /// Importa a chave pública RSA a partir do base64 configurado.
    /// </summary>
    internal static RSA ImportPublicKey(string publicKey)
    {
        var rsa = RSA.Create();

        try
        {
            rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(StripPem(publicKey)), out _);
            return rsa;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException)
        {
            rsa.Dispose();

            throw new InvalidOperationException(
                $"'{Section}:PublicKey' não é uma chave pública RSA válida. " +
                "Informe a chave do SGId do ambiente em base64 (SubjectPublicKeyInfo).",
                exception);
        }
    }

    private static string ResolveClientId(IConfiguration configuration, string current, List<string> warnings)
    {
        var clientId = current.Trim();

        foreach (var legacyKey in LegacyClientIdKeys)
        {
            var legacy = configuration[legacyKey]?.Trim();

            if (string.IsNullOrEmpty(legacy))
                continue;

            if (clientId.Length == 0)
            {
                clientId = legacy;
                warnings.Add(Deprecated(legacyKey, $"{Section}:ClientId"));
                continue;
            }

            // Os dois valores divergentes produzem um login que conclui e um acesso que é
            // negado logo depois. Melhor recusar a subida do que deixar isso acontecer.
            if (!string.Equals(clientId, legacy, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"'{Section}:ClientId' e '{legacyKey}' têm valores diferentes. " +
                    $"Os dois identificam o mesmo sistema no SGId; mantenha apenas '{Section}:ClientId'.");
        }

        Require(clientId, "ClientId", "Use o ClienteId do sistema no SGId.");

        return clientId;
    }

    private static string ResolveApiBaseUrl(IConfiguration configuration, string current, List<string> warnings)
    {
        if (!string.IsNullOrWhiteSpace(current))
            return current.Trim().TrimEnd('/');

        foreach (var (key, suffix) in LegacyApiUrlKeys)
        {
            var legacy = configuration[key]?.Trim().TrimEnd('/');

            if (string.IsNullOrEmpty(legacy) || !legacy.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                continue;

            warnings.Add(Deprecated(key, $"{Section}:ApiBaseUrl"));
            return legacy[..^suffix.Length];
        }

        return string.Empty;
    }

    private static string Fallback(
        IConfiguration configuration, string current, string legacyKey, string name, List<string> warnings)
    {
        if (!string.IsNullOrWhiteSpace(current))
            return current;

        var legacy = configuration[legacyKey];

        if (string.IsNullOrWhiteSpace(legacy))
            return string.Empty;

        warnings.Add(Deprecated(legacyKey, $"{Section}:{name}"));
        return legacy;
    }

    private static void ResolveSession(IConfiguration configuration, SGIdOptions options, List<string> warnings)
    {
        var current = configuration.GetSection($"{Section}:Session");
        var legacy = configuration.GetSection(LegacySessionSection);

        if (current.Exists() || !legacy.Exists())
            return;

        options.Session = new SGIdSessionOptions
        {
            CookieName = legacy["CookieName"] ?? options.Session.CookieName,
            CookieDomain = legacy["CookieDomain"],
            Secure = legacy.GetValue("SecureCookie", true),
            HttpOnly = legacy.GetValue("HttpOnlyCookie", true),
        };

        warnings.Add(Deprecated($"{LegacySessionSection}:*", $"{Section}:Session:*"));
    }

    private static void Require(string value, string name, string hint)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException($"'{Section}:{name}' não está configurado. {hint}");
    }

    private static void RequireAbsoluteUrl(string value, string name)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException($"'{Section}:{name}' deve ser uma URL http ou https completa.");
        }
    }

    private static string Deprecated(string oldKey, string newKey) =>
        $"A chave de configuração '{oldKey}' está obsoleta e será removida na versão 2.0. Use '{newKey}'.";

    private static string StripPem(string value)
    {
        var lines = value
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => !line.StartsWith("-----", StringComparison.Ordinal));

        return string.Concat(lines);
    }
}

/// <summary>Configuração do SGId já conferida, com os avisos gerados na leitura.</summary>
/// <param name="Options">Valores efetivos.</param>
/// <param name="Warnings">Avisos de chaves obsoletas, para registrar no log.</param>
public sealed record SGIdConfigurationResult(SGIdOptions Options, IReadOnlyList<string> Warnings);
