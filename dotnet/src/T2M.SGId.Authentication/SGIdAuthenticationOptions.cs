using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace T2M.SGId.Authentication;

/// <summary>
/// Ajustes de comportamento feitos em código, ao chamar <c>AddSGIdAuthentication</c>.
/// </summary>
/// <remarks>
/// As regras de validação do token (assinatura, expiração e algoritmo) não aparecem aqui
/// de propósito: ficam sempre ligadas.
/// </remarks>
public class SGIdAuthenticationOptions
{
    /// <summary>
    /// Aceita o token vindo do cookie de sessão (<c>SGId:Session:CookieName</c>) quando a
    /// requisição não traz o header <c>Authorization</c>.
    /// </summary>
    /// <remarks>
    /// Desligado por padrão. O pacote <c>T2M.SGId.Login</c> liga ao registrar o login no
    /// servidor. Ligar por conta própria exige proteção contra CSRF nas mutações.
    /// </remarks>
    public bool AcceptSessionCookie { get; set; }

    /// <summary>
    /// Chamado depois que o token foi validado e as roles projetadas. Serve para a
    /// aplicação acrescentar claims próprias à identidade.
    /// </summary>
    public Func<TokenValidatedContext, ClaimsIdentity, Task>? OnUserResolved { get; set; }
}

/// <summary>
/// Corpo das respostas 401 e 403, no contrato de erro adotado pelos sistemas T2M.
/// </summary>
/// <param name="Titulo">Resumo da categoria do erro.</param>
/// <param name="Status">O mesmo código HTTP da resposta.</param>
/// <param name="Tipo">Classificação legível.</param>
/// <param name="Detalhes">Mensagem escrita para o usuário.</param>
/// <param name="Instancia">Método e caminho da requisição.</param>
public sealed record SGIdErrorResponse(string Titulo, int Status, string Tipo, string Detalhes, string Instancia);
