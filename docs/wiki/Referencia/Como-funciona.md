# Como funciona

O mínimo para entender o que os pacotes fazem e por que pedem cada configuração.

## Quem é quem

| Peça | Papel |
|---|---|
| **SGId** | Autoridade de identidade. Autentica o colaborador (via Microsoft), guarda os sistemas, as roles e quem tem cada uma, e assina os tokens |
| **Sistema** | Cada aplicação T2M cadastrada no SGId (Intranet, SGA, SSR, DataCore…). Tem um `ClientId` e um `ClientSecret` |
| **Provedor** | Sistema que expõe uma API de integração (ex.: DataCore) |
| **Consumidor** | Sistema que chama a API de outro, com token de sistema (ex.: SGA chamando o DataCore) |

## O token

O SGId emite um **JWT assinado com RS256**, válido por **1 hora**, sem `iss` nem `aud`.
Quem recebe o token confere a assinatura com a **chave pública** do SGId, localmente, sem
chamar o SGId a cada requisição.

Claims de um token de usuário:

| Claim | Exemplo | Observação |
|---|---|---|
| `UsuarioId` | `42` | Id interno do SGId |
| `Email` | `ana@t2mlab.com` | **Chave do colaborador entre sistemas** |
| `Nome` | `Ana Souza` | |
| `Matricula` | `0088-000129` | Pode vir vazia |
| `Sistemas` | `ec2f49bf-…:INTRANET_COLABORADOR,INTRANET_ADMIN` | Uma claim por sistema em que o usuário tem role |
| `exp` | | Expiração |

Um único token carrega as roles do usuário em **todos** os sistemas. Cada API pega só a
entrada cujo prefixo é o seu próprio `ClientId`. É por isso que `SGId:ClientId` precisa ser
exatamente o `ClienteId` do cadastro: com outro valor, o login funciona e toda rota
protegida responde 403.

## Roles

Há dois tipos de role de sistema no SGId:

| Tipo | Nome | Quem recebe | Onde se vincula no SGId |
|---|---|---|---|
| **Usuário** | `{SISTEMA}_{NOME}`, ex. `SGA_GESTOR` | Colaborador | Tela **Roles** → **Atribuições** |
| **Sistema** (M2M) | `{SISTEMA}_SYS_{NOME}`, ex. `DATACORE_SYS_USUARIOS_READ` | Outro sistema | Tela **Roles** → **Concessões** |

O prefixo `{SISTEMA}` é o nome do sistema provedor. O SGId monta o nome final sozinho na
criação; você digita só a parte final.

Na API, as duas viram `ClaimTypes.Role`, e `[Authorize(Roles = "SGA_GESTOR")]` funciona
igual para as duas.

## Os dois logins

### Login de usuário

::: mermaid
sequenceDiagram
    participant N as Navegador
    participant F as Frontend do sistema
    participant A as API do sistema
    participant S as SGId
    N->>F: abre uma rota protegida
    F->>A: GET /api/auth/me
    A-->>F: 401
    F->>A: navega para /api/auth/login
    A->>N: grava cookie de state, redireciona
    N->>S: login (Microsoft)
    S->>N: redireciona para {frontend}/callback?code&state
    N->>F: /callback
    F->>A: POST /api/auth/callback {code, state}
    A->>S: troca o código (com o ClientSecret)
    S-->>A: token
    A->>N: grava cookie de sessão HttpOnly
    F->>A: GET /api/auth/me
    A-->>F: { name, email, roles }
:::

O código devolvido pelo SGId é de **uso único**. A troca exige o `ClientSecret`, que fica
só na API.

### Login de sistema (M2M)

::: mermaid
sequenceDiagram
    participant C as Consumidor (ex.: SGA)
    participant S as SGId
    participant P as Provedor (ex.: DataCore)
    C->>S: POST /api/token (client_credentials)
    S-->>C: token de sistema (1 h)
    C->>P: GET api/v1/integracoes/... com Bearer
    P-->>C: dados (ou 403 sem a concessão)
:::

O token de sistema tem a claim `token_use=client` e, em `Sistemas`, as roles que os
provedores concederam ao consumidor. O pacote `T2M.SGId` guarda o token em cache até 60 s
antes de vencer.

## Onde fica a sessão do usuário

| Modo | Quem troca o código | Onde fica o token | Como a API recebe |
|---|---|---|---|
| **Servidor** (padrão) | A API | Cookie `HttpOnly` (`t2m_sso`), invisível ao JavaScript | Cookie, mais token antiforgery nas alterações |
| **Legado** | O navegador | Cookie `authToken`, lido pelo JavaScript | Header `Authorization: Bearer` |

O modo legado é o fluxo antigo do SGA, SSR e DataCore. Ele coloca o `ClientSecret` no
bundle do frontend e expõe o token a qualquer script da página. Use só durante a migração.

## Sessão compartilhada entre sistemas

Se todos os sistemas gravam o mesmo cookie no domínio-pai (`.t2mlab.com`), quem já logou
num sistema abre o outro sem passar pelo SGId. Veja
[Sessão compartilhada](Sessao-compartilhada.md).

## Antiforgery

Com a sessão em cookie, o navegador envia o cookie sozinho, inclusive em requisições
disparadas por outro site. Por isso, toda operação que altera estado (POST, PUT, PATCH,
DELETE) exige também o header `X-XSRF-TOKEN`, que só o frontend do próprio sistema
consegue ler. Requisições com `Authorization: Bearer` são dispensadas.
