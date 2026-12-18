# Login com o SGId

Dois pacotes colocam qualquer sistema T2M atrás do **SGId**, o login único da empresa:

| Pacote | Onde | O que faz |
|---|---|---|
| `T2M.SGId` | API .NET 8 | Login, sessão em cookie, validação do token, roles, CORS, proteção contra CSRF e cliente do DataCore |
| `@t2m/sgid-auth` | Frontend React 18+ | Sessão na tela, guarda de rota, retorno do SGId, telas de carregando/erro e chamadas à API |

O jeito de integrar é sempre o mesmo, em todos os sistemas. O que muda de um sistema para
outro (roles, dados do usuário, visual das telas) entra pelos [ajustes](Personalizar.md).

## Em 4 passos

### 1. Cadastre o sistema no SGId

Peça o cadastro e receba `ClientId`, `ClientSecret` e a chave pública do ambiente.
Passo a passo em [Cadastro no SGId](Cadastro-no-SGId.md).

### 2. API

```bash
dotnet add package T2M.SGId
```

`Program.cs`:

```csharp
builder.Services.AddSGId(builder.Configuration);
builder.Services.AddControllers();

var app = builder.Build();

app.UseSGId();          // CORS, autenticação, autorização e rotas /api/auth/*
app.MapControllers();
app.Run();
```

`appsettings.{Ambiente}.json` (o secret vai no cofre, nunca no repositório):

```json
{
  "SGId": {
    "ClientId": "<do cadastro>",
    "ClientSecret": "",
    "PublicKey": "<chave pública do ambiente>",
    "ApiBaseUrl": "https://apisd.t2mlab.com/api.sgid-dev",
    "LoginUrl": "https://sgid-dev.t2mlab.com"
  },
  "Cors": { "AllowedOrigins": [ "https://meusistema-dev.t2mlab.com" ] }
}
```

Proteja as rotas como de costume:

```csharp
[Authorize(Roles = "MEUSISTEMA_ADMIN")]
```

### 3. Frontend

```bash
npm install @t2m/sgid-auth
```

`src/auth/sgid.ts`:

```ts
import { createSgidAuth } from '@t2m/sgid-auth';

export const sgid = createSgidAuth({ apiBaseUrl: import.meta.env.VITE_API_BASE_URL });
```

`App.tsx`:

```tsx
import { RequireAuth, SgidAuthProvider, SgidCallback } from '@t2m/sgid-auth/react';
import { sgid } from './auth/sgid';

<SgidAuthProvider auth={sgid}>
  <Routes>
    <Route path="/callback" element={<SgidCallback />} />
    <Route path="/" element={<RequireAuth><Inicio /></RequireAuth>} />
    <Route path="/admin" element={<RequireAuth roles="MEUSISTEMA_ADMIN"><Admin /></RequireAuth>} />
  </Routes>
</SgidAuthProvider>
```

Em qualquer componente:

```tsx
const { user, hasRole, signOut } = useSgidAuth();
```

Chamadas à API, já com sessão e proteção contra CSRF:

```ts
const pedidos = await sgid.request<Pedido[]>('/api/pedidos');
await sgid.request('/api/pedidos', { method: 'POST', body: novoPedido });
```

Com axios: `export const api = withSgid(axios.create({ baseURL }), sgid);`.

`.env`: só `VITE_API_BASE_URL`.

### 4. Rode

Na sua máquina, use o [SGId falso](Referencia/Desenvolvimento-local.md): o SGId de dev só
devolve o usuário para a URL de retorno cadastrada.

Abra qualquer página protegida: o navegador vai ao SGId e volta para a mesma página já
autenticado.

## O que vem pronto

Nada disto precisa ser escrito no sistema:

- validação do token (assinatura, expiração, algoritmo), sempre ligada;
- leitura das roles do sistema a partir da claim `Sistemas`;
- rotas `/api/auth/login`, `/callback`, `/me`, `/logout` e `/api/antiforgery/token`;
- cookie de sessão `HttpOnly` e `state` contra login forjado;
- token antiforgery exigido em toda alteração, e enviado pelo frontend sozinho;
- CORS com credenciais para as origens configuradas;
- trava contra laço de redirecionamento e volta para a página em que o usuário estava;
- telas padrão de carregando, sem permissão e erro com "Tentar novamente";
- respostas 401/403 no formato de erro da T2M;
- cliente do DataCore e token de sistema com cache, quando `DataCore:BaseUrl` existe;
- aviso no log para configuração perigosa (cookie sem `HttpOnly` ou sem `Secure`).

## Próximos passos

| Preciso… | Veja |
|---|---|
| saber todas as chaves de configuração e instalar pelo feed | [Configuração](Configuracao.md) |
| mudar o que `/me` devolve, trocar as telas, usar o DataCore, testar | [Personalizar](Personalizar.md) |
| entender um 401, 403, laço ou erro na subida | [Problemas comuns](Problemas-comuns.md) |
| migrar um sistema com código copiado (`JwtSettings`, `AuthGuard`) | [Migrar sistema existente](Referencia/Migrar-sistema-existente.md) |
| entender como funciona por dentro | [Referência](Referencia.md) |

## Situação atual

| Item | Situação |
|---|---|
| Versão | `T2M.SGId` 0.3.0 e `@t2m/sgid-auth` 0.3.0 (pré-1.0) |
| Feed Azure Artifacts | A criar |
| Repositório | A criar no projeto `T2M - Projetos` |
| Sistemas | Intranet e SGA migrados e testados localmente; ainda não publicados |
