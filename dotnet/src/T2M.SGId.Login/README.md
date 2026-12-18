# T2M.SGId.Login

Login do SGId concluído no servidor, para APIs ASP.NET Core (.NET 8).

O frontend só redireciona e repassa o código. A troca pelo token acontece na API, com o
`client_secret`, que nunca chega ao navegador. A sessão fica em cookie `HttpOnly`.

## Uso

```csharp
using T2M.SGId.Authentication;
using T2M.SGId.Login;

builder.Services.AddSGIdAuthentication(builder.Configuration);
builder.Services.AddSGIdLogin(builder.Configuration);
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseCors();             // com AllowCredentials e a origem do frontend
app.UseAuthentication();
app.UseAuthorization();

app.MapSGIdLogin();
app.MapControllers();
```

## Rotas

| Rota | Acesso | O que faz |
|---|---|---|
| `GET /api/auth/login` | anônimo | Grava o cookie de `state` e redireciona para o SGId |
| `POST /api/auth/callback` | anônimo | Recebe `{ "code", "state" }`, troca o código e grava a sessão. Responde 204 |
| `GET /api/auth/me` | autenticado | Devolve `{ name, email, roles }` |
| `POST /api/auth/logout` | autenticado | Apaga a sessão. Exige o token antiforgery. Responde 204 |
| `GET /api/antiforgery/token` | autenticado | Devolve `{ token, headerName }` e grava o cookie `XSRF-TOKEN` |

Os caminhos mudam em `SGIdLoginOptions.RoutePrefix` e `AntiforgeryTokenPath`.

## Fluxo

1. O frontend chama `GET /api/auth/me`. Em 401, navega para `/api/auth/login`.
2. A API redireciona para o SGId com `client_id`, `state` e `response_type=code`.
3. O SGId devolve o navegador para `{frontend}/callback?code=...&state=...`.
4. O frontend envia os dois valores em `POST /api/auth/callback`.
5. A API confere o `state` contra o cookie, troca o código, valida o token e grava a sessão.
6. O frontend chama `GET /api/auth/me` de novo.

O frontend precisa enviar cookies: `credentials: "include"` no `fetch` ou
`withCredentials: true` no axios.

## Configuração

```json
{
  "SGId": {
    "ClientId": "<ClienteId do sistema no SGId>",
    "ClientSecret": "<secret do cadastro>",
    "PublicKey": "<chave pública RSA do SGId>",
    "ApiBaseUrl": "https://apisd.t2mlab.com/api.sgid-dev",
    "LoginUrl": "https://sgid-dev.t2mlab.com",
    "Session": {
      "CookieName": "t2m_sso",
      "CookieDomain": "",
      "Secure": true,
      "HttpOnly": true
    }
  }
}
```

| Chave | Obrigatória | O que é |
|---|:---:|---|
| `SGId:ClientSecret` | sim | Secret do cadastro. É segredo |
| `SGId:ApiBaseUrl` | sim | Raiz da API do SGId. O pacote acrescenta `/api/Colaborador/login/getToken` |
| `SGId:LoginUrl` | sim | Frontend do SGId |
| `SGId:Session:CookieName` | não | Nome do cookie de sessão. Padrão `t2m_sso` |
| `SGId:Session:CookieDomain` | não | Vazio prende o cookie ao host. `.t2mlab.com` compartilha a sessão |
| `SGId:Session:Secure` | não | Exige HTTPS. Desligue só em desenvolvimento local com `http` |
| `SGId:Session:HttpOnly` | não | Mantém o token fora do alcance do JavaScript. Padrão `true` |

A URL de retorno (`{frontend}/callback`) é a cadastrada no SGId; não vai na requisição.

Durante a série 1.x, `SGId:TokenExchangeUrl` e a seção `Session` antiga
(`CookieName`, `CookieDomain`, `SecureCookie`, `HttpOnlyCookie`) ainda são lidas, com aviso.

## Proteção contra CSRF

Com sessão em cookie, toda operação que altera estado precisa do token antiforgery. O
frontend busca o token em `GET /api/antiforgery/token` e o envia no header `X-XSRF-TOKEN`.

Proteja as suas rotas:

```csharp
// Controllers
[HttpPost]
[ValidateSGIdAntiforgery]
public IActionResult Criar(...) { ... }

// Minimal API
app.MapPost("/api/itens", Criar).RequireAuthorization().RequireSGIdAntiforgery();
```

Requisições com `Authorization: Bearer` são dispensadas: a credencial é explícita e não pode
ser forjada por outro site.

## Resposta de `/me` personalizada

```csharp
builder.Services.AddSGIdLogin(builder.Configuration, options =>
{
    options.CurrentUserResponse = (http, user) => Task.FromResult<object>(new
    {
        user.Name,
        user.Email,
        user.Roles,
        IsAdmin = user.Roles.Contains("MEUSISTEMA_ADMIN"),
    });
});
```

## Erros do callback

| Status | Quando |
|---|---|
| 400 | Código ausente, `state` ausente ou divergente, código expirado ou já usado, token inválido |
| 502 | O SGId não respondeu ou respondeu com erro de servidor |

O corpo segue o contrato de erro da T2M, e `detalhes` pode ser exibido ao usuário.

## Diagnóstico

| Sintoma | Causa provável |
|---|---|
| Login conclui e a tela seguinte diz "Sessão de login inválida ou expirada" | Frontend e API em esquemas diferentes (`http` e `https`): o cookie de `state` não volta |
| `/me` responde 401 logo depois do callback | `SGId:Session:Secure` ligado com a API em `http`, ou CORS sem `AllowCredentials` |
| Logout responde 400 | Faltou o header `X-XSRF-TOKEN` |
| O SGId devolve um `state` antigo | Tentativa anterior guardada no navegador; refaça o login |
