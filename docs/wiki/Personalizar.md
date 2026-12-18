# Personalizar

O que cada sistema pode ajustar sem sair do padrão. Tudo aqui é opcional.

## API

Todos os ajustes ficam no mesmo lugar:

```csharp
builder.Services.AddSGId(builder.Configuration, sgid =>
{
    sgid.CurrentUser = ...;
    sgid.OnUserResolved = ...;
    sgid.ExposedHeaders = [...];
    sgid.Login = false;
});
```

### O que `/api/auth/me` devolve

Por padrão: `{ name, email, roles }`. Para acrescentar o que a tela precisa:

```csharp
sgid.CurrentUser = (http, user) => new
{
    user.Name,
    user.Email,
    user.Roles,
    Matricula = http.User.GetSGIdMatricula(),
    IsAdmin = user.Roles.Contains("MEUSISTEMA_ADMIN"),
};
```

### Claims próprias

Para acrescentar dados do sistema à identidade em toda requisição:

```csharp
sgid.OnUserResolved = async (context, identity) =>
{
    var db = context.HttpContext.RequestServices.GetRequiredService<MeuDbContext>();
    var email = context.Principal!.GetSGIdEmail();
    var solicitante = await db.Solicitantes.FirstOrDefaultAsync(s => s.Email == email);
    if (solicitante is not null)
        identity.AddClaim(new Claim("solicitanteId", solicitante.Id.ToString()));
};
```

Roda em toda requisição autenticada: mantenha barato ou use cache.

### Roles e policies

Ficam no sistema, como em qualquer API ASP.NET Core:

```csharp
[Authorize(Roles = "MEUSISTEMA_ADMIN")]
[Authorize(Roles = "MEUSISTEMA_ADMIN,MEUSISTEMA_GESTOR")]   // qualquer uma das duas
```

```csharp
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Gestao", p => p.RequireRole("MEUSISTEMA_ADMIN", "MEUSISTEMA_GESTOR"));
```

Para ler o usuário no código: `User.GetSGIdEmail()`, `GetSGIdNome()`, `GetSGIdMatricula()`,
`GetSGIdRoles()`. Nunca leia o e-mail do corpo da requisição.

### Headers que o frontend precisa ler

```csharp
sgid.ExposedHeaders = ["X-Pagination"];
```

### API sem tela (só para outros sistemas)

```csharp
sgid.Login = false;
```

Só valida `Authorization: Bearer`. Não cria rotas de login nem cookie.

### Proteção contra CSRF

Já vem ligada: toda action que altera estado (POST, PUT, PATCH, DELETE) exige o token
antiforgery quando a credencial é o cookie. Chamadas com `Bearer` não precisam. O frontend
envia o token sozinho. Não há nada a fazer nos controllers.

## DataCore e outros sistemas (M2M)

Com `DataCore:BaseUrl` preenchido, injete `IDataCoreClient`:

```csharp
public class SincronizacaoService(IDataCoreClient dataCore)
{
    public async Task ExecutarAsync(CancellationToken ct)
    {
        var usuarios = await dataCore.GetUsuariosAsync(ct);
        var clientes = await dataCore.GetClientesAsync(ct);
    }
}
```

O token de sistema é pedido, guardado em cache e renovado pelo pacote, com o mesmo
`ClientId` e `ClientSecret` do login. Falhas viram `SGIdIntegrationException`, com
`Failure` dizendo o motivo ([problemas comuns](Problemas-comuns.md#m2m-sgidintegrationexception)).

Para uma API de outro sistema que ainda não tem cliente pronto:

```csharp
builder.Services.AddHttpClient<OutroSistemaClient>(c => c.BaseAddress = new(builder.Configuration["OutroSistema:BaseUrl"]!))
    .AddSGIdClientCredentials();
```

### Rotas de integração existentes

Peça a concessão da role ao SGId ([como](Cadastro-no-SGId.md#5-integração-entre-sistemas-m2m)).

| Provedor | Método | Rota | Role a conceder |
|---|---|---|---|
| DataCore | `GetUsuariosAsync` | `GET api/v1/integracoes/usuarios` | `DATACORE_SYS_USUARIOS_READ` |
| DataCore | `GetUsuariosCargosAsync` | `GET api/v1/integracoes/usuarios/cargos` | `DATACORE_SYS_USUARIOS_CARGOS_READ` |
| DataCore | `GetCargoPorEmailAsync` | `GET api/v1/integracoes/usuarios/cargos/por-email` | `DATACORE_SYS_USUARIO_CARGO_READ` |
| DataCore | `GetClientesAsync` | `GET api/v1/integracoes/clientes` | `DATACORE_SYS_CLIENTES_READ` |
| DataCore | `GetCargosAsync` | `GET api/v1/integracoes/cargos` | `DATACORE_SYS_CARGOS_READ` |
| SGId | `ISGIdDirectoryClient.GetEmailsPorRoleAsync` | `GET api/v1/integracoes/usuarios?role=` | `SGID_SYS_USUARIOS_READ` |

### Prover uma rota de integração

```csharp
[HttpGet("api/v1/integracoes/pedidos")]
[Authorize(Roles = "MEUSISTEMA_SYS_PEDIDOS_READ")]
public Task<IActionResult> Listar() { ... }
```

- Rota sob `api/v1/integracoes/...`.
- Role de tipo **Sistema** (`{SISTEMA}_SYS_{NOME}`), uma por conjunto de dados.
- Sem policy de usuário na classe, ou o token de sistema é barrado antes.
- Acrescente a rota na tabela acima.

## Frontend

### Telas

O pacote traz telas simples de carregando, sem permissão e erro. Para usar o visual do
sistema, troque as que quiser, uma vez, no provedor:

```tsx
const telas: SgidScreens = {
  loading: <Spinner />,
  unauthorized: <SemPermissao />,
  error: (retry) => <FalhaDeLogin onTentarNovamente={retry} />,
};

<SgidAuthProvider auth={sgid} screens={telas}>
```

`retry` libera a trava contra laço e volta ao SGId. Numa guarda específica, as props
`fallback`, `unauthorized` e `error` de `RequireAuth` trocam só ali (por exemplo,
`unauthorized={<Navigate to="/sem-acesso" />}`).

### Usuário com campos do sistema

Se a API devolve mais campos em `/me`, crie um atalho tipado:

```ts
export interface Usuario extends SgidUser { matricula: string; isAdmin: boolean }

export const sgid = createSgidAuth<Usuario>({ apiBaseUrl: import.meta.env.VITE_API_BASE_URL });
export const useAuth = () => useSgidAuth<Usuario>();
```

### Depois do login

`SgidCallback` volta para a página que o usuário tentou abrir. Por padrão recarrega a
página; para navegar sem recarregar:

```tsx
function Callback() {
  const navigate = useNavigate();
  return <SgidCallback onSuccess={(pagina) => navigate(pagina, { replace: true })} />;
}
```

### Sair

```tsx
const { signOut } = useSgidAuth();
await signOut();   // não navegue depois: a guarda leva ao SGId
```

### axios

```ts
export const api = withSgid(axios.create({ baseURL: import.meta.env.VITE_API_BASE_URL }), sgid, {
  onUnauthorized: () => { /* sessão acabou */ },
});
```

Envia o cookie, põe o token antiforgery nas alterações e repete uma vez se ele tiver
vencido.

### Testes

```tsx
import { SgidAuthMockProvider } from '@t2m/sgid-auth/react';

render(
  <SgidAuthMockProvider user={{ name: 'Ana', email: 'ana@t2mlab.com', roles: ['MEUSISTEMA_ADMIN'] }}>
    <TelaAdmin />
  </SgidAuthMockProvider>,
);
```

Entrega a sessão pronta, sem chamar a API. Para conferir o logout:
`auth={{ signOut: vi.fn() }}`.

## Fora do padrão

Se um sistema precisa de algo que não está aqui, peça a mudança no pacote em vez de
contornar no sistema. Assim a próxima equipe ganha junto.
