# Migrar sistema existente

Para sistemas que integraram o SGId copiando código: `JwtSettings` no `appsettings`,
`ExtractRoles`, `DataCoreTokenService` no backend; `AuthGuard`, `AuthCallback`,
`LoginRedirect`, `PKCEUtils`, `cookieUtils` no frontend.

O destino é o mesmo de um sistema novo ([Início](../Inicio.md)). O caminho tem duas etapas,
que podem ir para produção separadas.

## Etapa 1: API com o pacote, frontend no modo legado

O usuário não percebe diferença: o frontend continua trocando o código e mandando `Bearer`.

### API

1. Instale `T2M.SGId`, chame `AddSGId` e `UseSGId` (com `sgid.Login = false` se o frontend
   ainda for legado e você não quiser as rotas `/api/auth/*` agora).
2. Apague:

| Apague | Substituído por |
|---|---|
| `AddJwtBearer`, `ExtractRoles`, `TokenValidationParameters`, `OnChallenge`/`OnForbidden` | `AddSGId` |
| `AddCors(...)`, `UseCors`, `UseAuthentication`, `UseAuthorization` | `AddSGId` + `UseSGId` |
| `DataCoreTokenService`, `DataCoreOptions`, chamadas HTTP diretas ao DataCore | `IDataCoreClient` |
| Referência direta a `Microsoft.AspNetCore.Authentication.JwtBearer` | Vem com o pacote |

3. A configuração antiga continua funcionando com aviso no log
   ([tabela](../Configuracao.md#nomes-antigos)). Aproveite para renomear.
4. Claims próprias vão para `OnUserResolved`
   ([exemplo](../Personalizar.md#claims-próprias)).
5. Troque `User.FindFirst("Email")` por `User.GetSGIdEmail()`.

Se o sistema tinha um serviço do DataCore usado pelo resto do código, mantenha a interface
e implemente por cima do `IDataCoreClient`. Foi o que o SGA fez.

### Frontend no modo legado

```ts
export const sgid = createSgidAuth({
  mode: 'legacy',
  clientId: import.meta.env.VITE_SGID_CLIENT_ID,
  clientSecret: import.meta.env.VITE_SGID_CLIENT_SECRET,
  loginUrl: import.meta.env.VITE_SGID_LOGIN_URL,
  tokenUrl: import.meta.env.VITE_SGID_TOKEN_URL,
  apiBaseUrl: import.meta.env.VITE_API_BASE_URL,
  cookieDomain: import.meta.env.VITE_SGID_COOKIE_DOMAIN,
});
```

| Variável | Nome antigo |
|---|---|
| `VITE_API_BASE_URL` | `VITE_BASE_URI`, `VITE_API_URL` |
| `VITE_SGID_CLIENT_ID` | `VITE_CLIENT_ID`, `VITE_SISTEMA_ID` |
| `VITE_SGID_CLIENT_SECRET` | `VITE_CLIENT_SECRET` (fica visível no bundle: a limitação do modo) |
| `VITE_SGID_LOGIN_URL` | igual |
| `VITE_SGID_TOKEN_URL` | igual (`{ApiBaseUrl}/api/Colaborador/login/getToken`) |
| `VITE_SGID_COOKIE_DOMAIN` | `VITE_COOKIE_DOMAIN` |

Troque os arquivos:

| Antigo | Novo |
|---|---|
| `AuthGuard.tsx` | `RequireAuth` |
| `AuthCallback.tsx` | `SgidCallback` |
| `LoginRedirect.tsx`, `PKCEUtils.ts`, `exchangeAccessCodeForToken.ts` | apague |
| Roles lidas do token em `validators.ts` | `useSgidAuth().hasRole` |
| Interceptor do axios que lê `authToken` | `withSgid(api, sgid)` |
| Logout que apaga o cookie e navega | `await signOut()`, sem navegar |

Procure redirecionamentos para variáveis que não existem mais (o SGA tinha um para
`VITE_AUTH_URL`) e apague.

## Etapa 2: login no servidor

1. API: tire o `sgid.Login = false` e preencha `Cors:AllowedOrigins`.
2. Frontend: tire o `mode: 'legacy'` e as variáveis `VITE_SGID_*`. Fica só
   `VITE_API_BASE_URL`. Os componentes não mudam.
3. **Gere um novo Client Secret** no SGId depois do deploy. O antigo esteve em bundles
   públicos.

Se o sistema dividia o cookie `authToken` com outros, combine a troca com eles antes
([sessão compartilhada](Sessao-compartilhada.md)).

## Conferência

- [ ] Login, logout e acesso negado funcionam com usuários reais em dev.
- [ ] Nenhum aviso de chave antiga no log.
- [ ] Nenhuma sobra: procure `JwtSettings`, `ExtractRoles`, `PKCE`, `VITE_CLIENT_SECRET`,
      `authToken`, `AddJwtBearer`.
- [ ] Integrações com o DataCore respondem.

A Intranet e o SGA foram migrados em `_teste-local-sgid/`; o `git diff` de cada pasta mostra
a migração completa.
