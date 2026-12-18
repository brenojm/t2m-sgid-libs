# T2M SGId — bibliotecas

Pacotes para integrar sistemas T2M ao SGId (login, roles e chamadas M2M ao DataCore).

| Pacote | Onde | Para quê |
|---|---|---|
| `T2M.SGId` | `dotnet/src/T2M.SGId` | `AddSGId` / `UseSGId`: traz os três abaixo |
| `T2M.SGId.Authentication` | `dotnet/src/T2M.SGId.Authentication` | Validação do token e roles |
| `T2M.SGId.Login` | `dotnet/src/T2M.SGId.Login` | Troca do código, cookie de sessão, antiforgery |
| `T2M.SGId.Client` | `dotnet/src/T2M.SGId.Client` | Token de sistema e cliente do DataCore |
| `@t2m/sgid-auth` | `node/sgid-auth` | Frontend React (modo `server` e legado) |

`tools/fake-sgid` é um SGId falso para desenvolvimento local.

Documentação: comece por [docs/wiki/Inicio.md](docs/wiki/Inicio.md).

## Testes

```bash
dotnet test dotnet/T2M.SGId.sln
cd node/sgid-auth && npm ci && npm test
```
