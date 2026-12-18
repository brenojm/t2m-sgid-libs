using Microsoft.AspNetCore.Http;

namespace T2M.SGId.Login;

/// <summary>Ajustes do login feitos em código, ao chamar <c>AddSGIdLogin</c>.</summary>
public class SGIdLoginOptions
{
    /// <summary>Prefixo das rotas de login, callback, usuário atual e logout.</summary>
    public string RoutePrefix { get; set; } = "/api/auth";

    /// <summary>Rota que entrega o token antiforgery ao frontend.</summary>
    public string AntiforgeryTokenPath { get; set; } = "/api/antiforgery/token";

    /// <summary>Cookie temporário que guarda o <c>state</c> durante o login.</summary>
    public string StateCookieName { get; set; } = "sgid_auth_state";

    /// <summary>
    /// Monta o corpo de <c>GET {RoutePrefix}/me</c>. Sem isto, a resposta é o próprio
    /// <see cref="SGIdCurrentUser"/>.
    /// </summary>
    /// <remarks>
    /// Serve para acrescentar o que o frontend precisa além de nome, e-mail e roles, como
    /// um indicador de administrador ou o resultado de uma regra de acesso do sistema.
    /// </remarks>
    public Func<HttpContext, SGIdCurrentUser, Task<object>>? CurrentUserResponse { get; set; }
}

/// <summary>Identidade do usuário autenticado, como devolvida ao frontend.</summary>
/// <param name="Name">Nome do colaborador.</param>
/// <param name="Email">E-mail corporativo.</param>
/// <param name="Roles">Roles do usuário neste sistema.</param>
public sealed record SGIdCurrentUser(string Name, string Email, IReadOnlyList<string> Roles);
