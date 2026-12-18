# T2M.SGId.Authentication

Autenticação de APIs ASP.NET Core (.NET 8) contra os tokens emitidos pelo SGId.

O pacote valida a assinatura RS256 com a chave pública do SGId, converte as roles da claim
`Sistemas` em `ClaimTypes.Role` e devolve 401 e 403 em JSON, no contrato de erro da T2M.

## Uso

```csharp
using T2M.SGId.Authentication;

builder.Services.AddSGIdAuthentication(builder.Configuration);
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseAuthentication();   // sempre antes de UseAuthorization
app.UseAuthorization();
```

Depois disso `[Authorize]` e `[Authorize(Roles = "MEUSISTEMA_ADMIN")]` funcionam.

## Configuração

```json
{
  "SGId": {
    "ClientId": "<ClienteId do sistema no SGId>",
    "PublicKey": "<chave pública RSA do SGId, em base64>",
    "ClockSkewSeconds": 30
  }
}
```

| Chave | Obrigatória | O que é |
|---|:---:|---|
| `SGId:ClientId` | sim | `ClienteId` do sistema. Filtra as roles da claim `Sistemas` |
| `SGId:PublicKey` | sim | Chave pública RSA do SGId do ambiente (SubjectPublicKeyInfo em base64) |
| `SGId:ClockSkewSeconds` | não | Tolerância na expiração, de 0 a 300. Padrão 30 |

Em variável de ambiente: `SGId__ClientId`, `SGId__PublicKey`.

A aplicação não sobe se faltar uma chave obrigatória ou se a chave pública for inválida. A
mensagem do erro diz qual chave corrigir.

### Chaves antigas

Durante a série 1.x o pacote ainda lê `JwtSettings:PublicKey`, `JwtSettings:SystemId`,
`JwtSettings:SistemaId` e `Session:*`, e registra um aviso no log para cada uma. Elas saem
na versão 2.0.

Se `SGId:ClientId` e `JwtSettings:SystemId` existirem com valores diferentes, a aplicação
não sobe.

## O que o token precisa ter

- Assinatura RS256 feita com a chave privada do SGId.
- Claim `exp`.
- Claims `Sistemas` no formato `{ClienteId}:ROLE_A,ROLE_B`. Só as entradas do `ClientId`
  configurado viram role.

Assinatura, expiração e algoritmo são sempre conferidos. Não existe chave para desligar.

## Lendo o usuário

```csharp
var email = User.GetSGIdEmail();          // chave do colaborador entre os sistemas
var nome = User.GetSGIdNome();
var matricula = User.GetSGIdMatricula();  // pode vir nula
var roles = User.GetSGIdRoles();
var ehSistema = User.IsSGIdClientToken(); // token client_credentials
```

`ClaimTypes.Email` e `ClaimTypes.Name` também são preenchidos, então `User.Identity.Name`
devolve o nome.

## Claims próprias da aplicação

```csharp
builder.Services.AddSGIdAuthentication(builder.Configuration, options =>
{
    options.OnUserResolved = (context, identity) =>
    {
        identity.AddClaim(new Claim("solicitanteId", context.Principal!.GetSGIdUsuarioId() ?? ""));
        return Task.CompletedTask;
    };
});
```

## Cookie de sessão

`AcceptSessionCookie` faz o pacote ler o token do cookie `SGId:Session:CookieName` quando a
requisição não traz o header `Authorization`. Fica desligado por padrão; o pacote
`T2M.SGId.Login` liga ao registrar o login no servidor.

## Respostas de erro

```json
{
  "titulo": "Acesso não autorizado",
  "status": 401,
  "tipo": "Acesso Não Autorizado",
  "detalhes": "Token ausente ou inválido. Faça login e envie um token válido.",
  "instancia": "GET /api/relatorios"
}
```

## Diagnóstico

| Sintoma | Causa provável |
|---|---|
| Tudo responde 403 com o token certo | A role não está cadastrada no SGId, ou `SGId:ClientId` não é o `ClienteId` real |
| Tudo responde 401 | `SGId:PublicKey` é de outro ambiente |
| A aplicação não sobe | Falta uma chave obrigatória; leia a mensagem da exceção |

Para conferir as roles, decodifique o token e veja a claim `Sistemas`.
