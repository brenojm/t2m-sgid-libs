using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using T2M.SGId.Login;

namespace T2M.SGId;

/// <summary>
/// O que cada sistema pode ajustar ao chamar <c>AddSGId</c>. Tudo é opcional.
/// </summary>
/// <remarks>
/// As regras de segurança (validação do token, cookie, state, antiforgery) não aparecem aqui
/// de propósito: são iguais em todos os sistemas.
/// </remarks>
public sealed class SGIdSetup
{
    /// <summary>
    /// Liga o login de usuários: rotas <c>/api/auth/*</c>, sessão em cookie e antiforgery.
    /// Padrão <c>true</c>.
    /// </summary>
    /// <remarks>
    /// Desligue em APIs que só recebem chamadas de outros sistemas (M2M) ou só aceitam
    /// <c>Authorization: Bearer</c>.
    /// </remarks>
    public bool Login { get; set; } = true;

    /// <summary>
    /// Monta o corpo de <c>GET /api/auth/me</c>. Sem isto, a resposta é
    /// <c>{ name, email, roles }</c>.
    /// </summary>
    /// <example><code>sgid.CurrentUser = (http, user) => new { user.Name, user.Email, user.Roles, Matricula = http.User.GetSGIdMatricula() };</code></example>
    public Func<HttpContext, SGIdCurrentUser, object>? CurrentUser { get; set; }

    /// <summary>
    /// Chamado a cada requisição autenticada, depois que as roles do sistema foram lidas.
    /// Serve para acrescentar claims próprias do sistema.
    /// </summary>
    public Func<TokenValidatedContext, ClaimsIdentity, Task>? OnUserResolved { get; set; }

    /// <summary>
    /// Headers de resposta que o frontend pode ler numa chamada entre origens, por exemplo
    /// <c>X-Pagination</c>.
    /// </summary>
    public string[] ExposedHeaders { get; set; } = [];
}
