# Bibliotecas SGId/DataCore — configuração padrão e divergências atuais

> Etapa 1 do trabalho: definir o contrato antes de escrever código.
> Levantado em 2026-11-16 lendo SGId, DataCore, SGA, Intranet (SGI), SSR e SCA.
> Nomes de pacote, repositório e chaves são **proposta** até a seção 6 ser respondida.

---

## 1. O que as bibliotecas cobrem

| Pacote | Conteúdo | Fonte do código |
|---|---|---|
| `T2M.SGId.Authentication` (NuGet) | `AddSGIdAuthentication`: validação RS256, projeção de roles da claim `Sistemas`, 401/403 em JSON, leitura opcional do cookie de sessão | Intranet |
| `T2M.SGId.Login` (NuGet) | Endpoints `/api/auth/login`, `/callback`, `/me`, `/logout`, cookie de sessão, `state`, antiforgery | Intranet |
| `T2M.SGId.Client` (NuGet) | Token M2M (`client_credentials`) com cache, cliente tipado do DataCore e do SGId (`integracoes/*`) | Intranet + SGA |
| `@t2m/sgid-auth` (npm) | Guard, callback, provider de sessão, leitura de roles; headless, sem UI | Intranet + SGA |

Ficam **fora**: constantes de role e policies de cada sistema, workers de sincronização, componentes visuais.

Todos os backends estão em `net8.0`, então os pacotes NuGet miram `net8.0`.

---

## 2. Configuração padrão — backend

Uma seção `SGId` e uma `DataCore`. Substituem `JwtSettings`, `AppSettings:SistemaId`, e as credenciais duplicadas dentro de `DataCore`.

```json
{
  "SGId": {
    "ClientId": "",
    "ClientSecret": "",
    "PublicKey": "",
    "ApiBaseUrl": "",
    "LoginUrl": "",
    "ClockSkewSeconds": 30,
    "Session": {
      "CookieName": "t2m_sso",
      "CookieDomain": "",
      "Secure": true,
      "HttpOnly": true
    }
  },
  "DataCore": {
    "BaseUrl": "",
    "CacheMinutes": 10
  }
}
```

| Chave | Obrigatória | Segredo | O que é | Substitui |
|---|:---:|:---:|---|---|
| `SGId:ClientId` | sim | não | `ClienteId` do sistema no SGId. Serve para pedir token **e** para filtrar a claim `Sistemas` | `JwtSettings:SystemId`, `JwtSettings:SistemaId` (SSR), `AppSettings:SistemaId` (SGA), `SGId:ClientId`, `DataCore:ClientId` |
| `SGId:PublicKey` | sim | não | Chave pública RSA do SGId, base64 SPKI, sem cabeçalho PEM | `JwtSettings:PublicKey` |
| `SGId:ClientSecret` | só com Login ou Client | **sim** | Secret emitido no cadastro | `SGId:ClientSecret`, `DataCore:ClientSecret` |
| `SGId:ApiBaseUrl` | só com Login ou Client | não | Raiz da API do SGId, ex. `https://apisd.t2mlab.com/api.sgid-dev` | `SGId:TokenExchangeUrl`, `DataCore:TokenUrl` |
| `SGId:LoginUrl` | só com Login | não | Frontend do SGId | `SGId:LoginUrl` |
| `SGId:ClockSkewSeconds` | não | não | Tolerância de expiração. Padrão 30 | valor fixo no código |
| `SGId:Session:*` | não | não | Cookie de sessão (só com Login) | `Session:*` |
| `DataCore:BaseUrl` | só com cliente DataCore | não | Raiz do DataCore, **sem** `/api` | `DataCore:BaseUrl` |
| `DataCore:CacheMinutes` | não | não | Cache da lista de usuários. 0 desliga | `DataCore:CacheMinutes` |

Regras do desenho:

- **Um só identificador.** `ClientId` e `SystemId` são o mesmo GUID em todos os cadastros lidos. Duas chaves só criam a chance de divergirem (login conclui, acesso é negado).
- **URLs derivadas.** A lib monta `{ApiBaseUrl}/api/token` e `{ApiBaseUrl}/api/Colaborador/login/getToken`. As rotas de integração do DataCore (`api/v1/integracoes/usuarios` etc.) viram constantes da lib, sem chave de configuração.
- **Validação na subida.** Chave obrigatória ausente derruba a aplicação com mensagem que diz qual chave falta.
- **Validação de token não é configurável.** Assinatura, expiração e algoritmo ficam sempre ligados. Só o `ClockSkew` é ajustável.
- **Variável de ambiente:** `SGId__ClientId`, `SGId__Session__CookieDomain` etc.

Uso esperado:

```csharp
builder.Services.AddSGIdAuthentication(builder.Configuration);   // todo backend
builder.Services.AddSGIdLogin(builder.Configuration);            // quem faz a troca no servidor
builder.Services.AddSGIdClient(builder.Configuration)            // quem consome M2M
                .AddDataCoreClient();
app.MapSGIdLogin();                                              // /api/auth/*
```

---

## 3. Configuração padrão — frontend

| Variável | Modo | O que é | Substitui |
|---|---|---|---|
| `VITE_API_BASE_URL` | os dois | Origem da API do próprio sistema | `VITE_BASE_URI` (SGId, SGA), `VITE_API_URL` (DataCore) |
| `VITE_SGID_CLIENT_ID` | legado | Client ID | `VITE_CLIENT_ID`, `VITE_SISTEMA_ID` |
| `VITE_SGID_LOGIN_URL` | legado | Frontend do SGId | igual |
| `VITE_SGID_TOKEN_URL` | legado | Troca do código | igual |
| `VITE_SGID_CLIENT_SECRET` | legado | Secret no bundle | `VITE_CLIENT_SECRET` |
| `VITE_SGID_COOKIE_DOMAIN` | legado | Domínio do cookie `authToken` | `VITE_COOKIE_DOMAIN` (só SGA) |

- **Modo servidor (padrão):** o frontend só conhece `VITE_API_BASE_URL`. Login, troca e sessão ficam na API (`T2M.SGId.Login`). Nenhum segredo no navegador.
- **Modo legado:** o fluxo atual de SGA/SSR/DataCore, com troca no navegador e cookie `authToken`. Existe para migrar sem mudar comportamento; não é o destino.

A lib não lê `import.meta.env`. A aplicação passa um objeto de configuração, e a lib valida na inicialização:

```ts
createSgidAuth({ mode: "server", apiBaseUrl: import.meta.env.VITE_API_BASE_URL });
```

---

## 4. Divergências — backend

### 4.1 Validação do token

| | SGId | DataCore | SGA | SCA | SSR | Intranet |
|---|---|---|---|---|---|---|
| Assinatura | ligada | ligada | ligada | ligada | **configurável, padrão desligada** | ligada |
| Expiração | ligada | ligada | ligada | ligada | **configurável, padrão desligada** | ligada |
| `ClockSkew` | 0 | 0 | 0 | 0 | 0 | 30 s |
| `ValidAlgorithms` = RS256 | não | não | não | não | não | sim |
| `RequireExpirationTime` | não | não | não | não | não | sim |
| `SaveToken` | sim | sim | sim | sim | sim | não |
| Origem do token | header | header | header | header | header | cookie, header prevalece |
| 401 em JSON | sim | sim | sim | sim | sim | via handler próprio |
| 403 em JSON | sim | sim | sim | sim | **não tem** | via handler próprio |
| Log de falha | logger | logger | logger | logger | `Console.WriteLine` com a mensagem | logger, só a categoria |
| Falha clara sem `PublicKey` | não | não | não | não | não | sim |

**Proposta:** o comportamento da Intranet vira o padrão. A leitura do cookie só é ativada com `AddSGIdLogin`.

### 4.2 Claims projetadas

| Sistema | Além de `ClaimTypes.Role` |
|---|---|
| SGId, SGA | nada |
| DataCore | `Email`, `UsuarioId`, `SystemAccess` |
| SCA | `Email`, `UsuarioId` |
| SSR | `matricula`, `email`, `solicitanteId` (minúsculas) |
| Intranet | `ClaimTypes.Email`, `ClaimTypes.Name` |

**Proposta:** a lib projeta `ClaimTypes.Role`, `ClaimTypes.Email` e `ClaimTypes.Name`, mantém as claims originais (`Email`, `Nome`, `Matricula`, `UsuarioId`) e expõe um `ISGIdUser` tipado. Claims próprias (`solicitanteId`, `SystemAccess`) ficam num gancho `OnUserResolved` da aplicação.

### 4.3 Nomes de configuração

| Assunto | Variações encontradas |
|---|---|
| Id do sistema | `JwtSettings:SystemId` (5 sistemas), `JwtSettings:SistemaId` (SSR), `AppSettings:SistemaId` (SGA, além da outra) |
| Chaves sem uso | `JwtSettings:Issuer` e `Audience` em SGId, DataCore e SGA; `JwtSettings:ClientId` no SSR |
| Credencial M2M | `DataCore:ClientId`/`ClientSecret` (SGA, SSR, SGId) contra `SGId:ClientId`/`ClientSecret` (Intranet) |
| Rota de usuários | `DataCore:UsuariosPath` (SGA, SGId) contra `DataCore:UsersPath` (Intranet); SSR não tem chave |
| Agendamento | `DataCoreSync` (SGA) contra `DataCoreSyncSettings` (SSR) |
| CORS | `Cors:AllowedOrigins` (Intranet, SCA) contra `AllowedOrigins` na raiz (SSR) |

### 4.4 Token M2M e consumo

| | SGA | SSR | Intranet | SGId | SCA |
|---|---|---|---|---|---|
| Cache + semáforo | sim | sim | sim | emite em processo | não usa M2M |
| `HttpClient` | `IHttpClientFactory` | `new HttpClient()` fixo | `IHttpClientFactory` | injetado | injetado |
| Erro 401/403 explicado | sim, com a URL | a confirmar | exceção genérica de upstream | sim | engole a exceção e devolve `default` |
| Cache da resposta | não | não | 10 min | não | não |

O SCA chama `GET {AppSettings:SyncURL}/api/v1/colaboradores` sem token, fora do padrão `integracoes/*`. Precisa confirmar qual serviço atende essa rota antes de migrar.

---

## 5. Divergências — frontend

| | SGId | DataCore | SGA | SSR | SCA | Intranet |
|---|---|---|---|---|---|---|
| React | não declarado | 18 | 18 | 19 | `latest` | 19 |
| Router | 7 | **6** | 7 | 7 | `latest` | 7 |
| Linguagem | TS | TS | TS | **JS** | TS | TS |
| HTTP | axios | axios | axios | axios | fetch | fetch |
| UI | MUI + Bootstrap | MUI | MUI + Bootstrap | MUI | MUI | MUI |
| Troca do código | navegador | navegador | navegador | navegador | **não tem fluxo próprio** | servidor |
| Sessão | cookie `authToken` | cookie `authToken` | cookie `authToken` | cookie `authToken` | cookie `authToken` | cookie HttpOnly |
| Origem da API | `VITE_BASE_URI` | `VITE_API_URL` | `VITE_BASE_URI` | `VITE_API_BASE_URL` | `VITE_API_BASE_URL` | `VITE_API_BASE_URL` |
| Domínio do cookie | fixo | fixo | `VITE_COOKIE_DOMAIN` | fixo | fixo | config do servidor |

Consequências para a lib:

- `peerDependencies`: `react >=18`, `react-router-dom >=6.4`. Sem dependência de MUI, Bootstrap ou axios.
- Publicar com tipos `.d.ts`; o SSR consome em JS sem mudança.
- O SCA só lê o cookie `authToken`; não achei guard nem callback nele. Ele depende de outro sistema gravar o cookie, ou o fluxo está em arquivo que a busca não pegou. Confirmar.

### Achados no fluxo atual que a lib não deve copiar

1. **O PKCE não é verificado.** O frontend gera `code_verifier` e manda o `code_challenge`, mas a troca (`login/getToken`) só recebe `clientId`, `clientSecret` e `accessCode`. O verificador nunca é enviado nem conferido.
2. **O `state` não é comparado.** O `AuthCallback` do manual só checa se `state` veio na URL; não compara com o `oauth_state` guardado. A Intranet compara, em tempo fixo, no servidor.
3. **`VITE_CLIENT_SECRET` no bundle** em SGId, DataCore, SGA e SSR.
4. **A confirmar no SGId, fora do escopo da lib:** `POST Colaborador/login` é `AllowAnonymous` e lê o token da Microsoft com `ReadJwtToken`, que não valida assinatura. Se não houver outra barreira, um token forjado com um e-mail válido gera um `accessCode`.

---

## 6. Decisões pendentes

| # | Decisão | Recomendação |
|---|---|---|
| D1 | Repositório | Um repositório novo no Azure DevOps (`T2M - Projetos`), com `dotnet/` e `node/` |
| D2 | Nomes | `T2M.SGId.Authentication`, `T2M.SGId.Login`, `T2M.SGId.Client`; npm `@t2m/sgid-auth` |
| D3 | Feed | Um feed do Azure Artifacts no projeto, servindo NuGet e npm. Precisa ser criado por quem administra a organização `t2m-lab` |
| D4 | Seção de configuração | `SGId` + `DataCore`, como na seção 2 |
| D5 | Fluxo padrão do frontend | Troca no servidor; modo legado só para migração |
| D6 | Aplicação piloto | Intranet (o código sai dela), depois SGA |
| D7 | Compatibilidade de chaves | Versão 1.x aceita os nomes antigos (`JwtSettings:*`) com aviso no log; 2.0 remove |

## 7. Próximos passos

1. Responder a seção 6.
2. Criar o feed e o repositório.
3. Extrair `T2M.SGId.Authentication` da Intranet, com os testes de `ExtractRoles` que ela já tem.
4. Extrair `T2M.SGId.Client` e `T2M.SGId.Login`.
5. Extrair `@t2m/sgid-auth`.
6. Trocar o código da Intranet pelos pacotes e validar o login ponta a ponta.
