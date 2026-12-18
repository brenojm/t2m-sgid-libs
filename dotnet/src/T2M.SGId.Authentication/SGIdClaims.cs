using System.Security.Claims;

namespace T2M.SGId.Authentication;

/// <summary>Nomes das claims presentes nos tokens emitidos pelo SGId.</summary>
public static class SGIdClaimTypes
{
    /// <summary>Id interno do colaborador no SGId.</summary>
    public const string UsuarioId = "UsuarioId";

    /// <summary>Matrícula do colaborador. Pode vir vazia.</summary>
    public const string Matricula = "Matricula";

    /// <summary>E-mail corporativo: a chave do colaborador entre os sistemas.</summary>
    public const string Email = "Email";

    /// <summary>Nome do colaborador ou, no token de sistema, do aplicativo.</summary>
    public const string Nome = "Nome";

    /// <summary>
    /// Roles agrupadas por sistema, uma claim por sistema, no formato
    /// <c>{clienteId}:{ROLE_A,ROLE_B}</c>.
    /// </summary>
    public const string Sistemas = "Sistemas";

    /// <summary>Presente só no token de sistema (<c>client_credentials</c>).</summary>
    public const string TokenUse = "token_use";

    /// <summary>Valor de <see cref="TokenUse"/> no token de sistema.</summary>
    public const string TokenUseClient = "client";
}

/// <summary>Leitura das roles da claim <c>Sistemas</c>.</summary>
public static class SGIdRoles
{
    /// <summary>
    /// Devolve as roles que pertencem a <paramref name="clientId"/>. Entradas de outros
    /// sistemas e entradas malformadas são ignoradas.
    /// </summary>
    /// <param name="sistemasClaims">Valores das claims <c>Sistemas</c> do token.</param>
    /// <param name="clientId"><c>ClienteId</c> do sistema que está validando o token.</param>
    public static IReadOnlyList<string> Extract(IEnumerable<string> sistemasClaims, string clientId)
    {
        ArgumentNullException.ThrowIfNull(sistemasClaims);

        var roles = new List<string>();

        if (string.IsNullOrWhiteSpace(clientId))
            return roles;

        foreach (var claim in sistemasClaims)
        {
            var parts = claim.Split(':', 2);
            if (parts.Length < 2)
                continue;

            if (!string.Equals(parts[0].Trim(), clientId.Trim(), StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var role in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!roles.Contains(role, StringComparer.Ordinal))
                    roles.Add(role);
            }
        }

        return roles;
    }
}

/// <summary>Atalhos para ler os dados do SGId no usuário autenticado.</summary>
public static class SGIdClaimsPrincipalExtensions
{
    /// <summary>E-mail corporativo do colaborador, ou <c>null</c> no token de sistema.</summary>
    public static string? GetSGIdEmail(this ClaimsPrincipal user) => Find(user, SGIdClaimTypes.Email);

    /// <summary>Nome do colaborador ou do aplicativo.</summary>
    public static string? GetSGIdNome(this ClaimsPrincipal user) => Find(user, SGIdClaimTypes.Nome);

    /// <summary>Matrícula do colaborador. Pode ser <c>null</c>.</summary>
    public static string? GetSGIdMatricula(this ClaimsPrincipal user) => Find(user, SGIdClaimTypes.Matricula);

    /// <summary>Id interno do colaborador no SGId.</summary>
    public static string? GetSGIdUsuarioId(this ClaimsPrincipal user) => Find(user, SGIdClaimTypes.UsuarioId);

    /// <summary>Roles do usuário neste sistema, já filtradas pelo <c>ClientId</c>.</summary>
    public static IReadOnlyList<string> GetSGIdRoles(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return user.FindAll(ClaimTypes.Role).Select(claim => claim.Value).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Indica se o token é de sistema (<c>client_credentials</c>), e não de um colaborador.
    /// </summary>
    public static bool IsSGIdClientToken(this ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);

        return user.HasClaim(SGIdClaimTypes.TokenUse, SGIdClaimTypes.TokenUseClient);
    }

    private static string? Find(ClaimsPrincipal user, string type)
    {
        ArgumentNullException.ThrowIfNull(user);

        var value = user.FindFirst(type)?.Value;
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
