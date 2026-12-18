# T2M.SGId.Client

Integração entre sistemas (M2M) da T2M para .NET 8.

O pacote obtém o token de sistema do SGId por `client_credentials`, mantém esse token em
cache e oferece clientes tipados para as APIs de integração do DataCore e do SGId.

## Uso

```csharp
using T2M.SGId.Client;

builder.Services
    .AddSGIdClient(builder.Configuration)
    .AddDataCoreClient()          // IDataCoreClient
    .AddSGIdDirectoryClient();    // ISGIdDirectoryClient
```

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

## Configuração

```json
{
  "SGId": {
    "ClientId": "<ClienteId do sistema no SGId>",
    "ClientSecret": "<secret do cadastro>",
    "ApiBaseUrl": "https://apisd.t2mlab.com/api.sgid-dev"
  },
  "DataCore": {
    "BaseUrl": "https://apisd.t2mlab.com/api.datacore-dev",
    "CacheMinutes": 10
  }
}
```

| Chave | Obrigatória | O que é |
|---|:---:|---|
| `SGId:ClientId` | sim | `ClienteId` do sistema no SGId |
| `SGId:ClientSecret` | sim | Secret do cadastro. É segredo: use `user-secrets` ou variável de ambiente |
| `SGId:ApiBaseUrl` | sim | Raiz da API do SGId. O pacote acrescenta `/api/token` |
| `DataCore:BaseUrl` | com `AddDataCoreClient` | Raiz do DataCore, sem o `/api` |
| `DataCore:CacheMinutes` | não | Cache da lista de usuários. Padrão 10; 0 desliga |

O cadastro é o mesmo usado no login do sistema. Não existe credencial separada por provedor.

A aplicação não sobe se faltar uma chave obrigatória.

### Chaves antigas

Durante a série 1.x o pacote ainda lê `DataCore:ClientSecret` como secret e deduz
`SGId:ApiBaseUrl` de `DataCore:TokenUrl` ou de `SGId:TokenExchangeUrl`, com aviso no log.
`DataCore:ClientId`, `DataCore:UsuariosPath`, `DataCore:UsersPath` e `DataCore:ClientesPath`
não são mais lidas: o id vem de `SGId:ClientId` e as rotas são fixas.

## Rotas e roles

Cada rota exige uma role concedida ao sistema no SGId (concessão de sistema, não de usuário).

| Método | Rota | Role |
|---|---|---|
| `IDataCoreClient.GetUsuariosAsync` | `GET api/v1/integracoes/usuarios` | `DATACORE_SYS_USUARIOS_READ` |
| `IDataCoreClient.GetUsuariosCargosAsync` | `GET api/v1/integracoes/usuarios/cargos` | `DATACORE_SYS_USUARIOS_CARGOS_READ` |
| `IDataCoreClient.GetCargoPorEmailAsync` | `GET api/v1/integracoes/usuarios/cargos/por-email` | `DATACORE_SYS_USUARIO_CARGO_READ` |
| `IDataCoreClient.GetClientesAsync` | `GET api/v1/integracoes/clientes` | `DATACORE_SYS_CLIENTES_READ` |
| `IDataCoreClient.GetCargosAsync` | `GET api/v1/integracoes/cargos` | `DATACORE_SYS_CARGOS_READ` |
| `ISGIdDirectoryClient.GetEmailsPorRoleAsync` | `GET api/v1/integracoes/usuarios?role=` | `SGID_SYS_USUARIOS_READ` |

`GetCargoPorEmailAsync` e `GetEmailsPorRoleAsync` devolvem `null` em 404.

Só `GetUsuariosAsync` usa cache.

## Erros

Toda falha vira `SGIdIntegrationException`, com `Failure`, `Url` e `StatusCode`.

| `Failure` | Quando | O que conferir |
|---|---|---|
| `InvalidCredentials` | O SGId respondeu 400 ou 401 ao emitir o token | `SGId:ClientId`, `SGId:ClientSecret`, sistema ativo no SGId |
| `Unauthorized` | O provedor respondeu 401 | A `PublicKey` do provedor é a do SGId que emitiu o token? |
| `Forbidden` | O provedor respondeu 403 | A URL, a concessão da role e o `ClientId` do provedor, nessa ordem |
| `Unavailable` | Rede, tempo esgotado ou 5xx | Disponibilidade do outro sistema |
| `UnexpectedResponse` | Outro status ou corpo inesperado | Versão da API do provedor |

No DataCore, uma rota inexistente também responde 403. Por isso a mensagem traz a URL.

A mensagem é para quem opera o sistema. Não a exiba ao usuário final.

Em 401 do provedor, o pacote descarta o token, emite outro e repete a chamada uma vez.

## Token em outros clientes HTTP

Para chamar uma rota de integração que ainda não tem cliente tipado:

```csharp
builder.Services.AddHttpClient<MeuCliente>().AddSGIdClientCredentials();
```

Ou injete `ISGIdTokenProvider` e chame `GetTokenAsync`.
