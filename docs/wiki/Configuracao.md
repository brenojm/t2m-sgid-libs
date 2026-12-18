# Configuração

Todo sistema usa os mesmos nomes. Os pacotes leem exatamente estas chaves.

## API (.NET)

```json
{
  "SGId": {
    "ClientId": "",
    "ClientSecret": "",
    "PublicKey": "",
    "ApiBaseUrl": "https://apisd.t2mlab.com/api.sgid-dev",
    "LoginUrl": "https://sgid-dev.t2mlab.com",
    "Session": {
      "CookieDomain": ""
    }
  },
  "Cors": {
    "AllowedOrigins": [ "https://meusistema-dev.t2mlab.com" ]
  },
  "DataCore": {
    "BaseUrl": "https://apisd.t2mlab.com/api.datacore-dev"
  }
}
```

### Obrigatórias

A API não sobe sem elas, e a mensagem diz qual falta.

| Chave | O que é |
|---|---|
| `SGId:ClientId` | `ClienteId` do sistema no SGId. Identifica o sistema e filtra as roles |
| `SGId:ClientSecret` | Secret do cadastro. **Segredo**: só no cofre ou em `user-secrets` |
| `SGId:PublicKey` | Chave pública RSA do SGId do ambiente, em base64 |
| `SGId:ApiBaseUrl` | Raiz da API do SGId, sem `/api` no fim |
| `SGId:LoginUrl` | Endereço da tela de login do SGId |

### Opcionais

| Chave | Padrão | O que é |
|---|---|---|
| `Cors:AllowedOrigins` | vazio | Origens do frontend. Vazio só serve se o frontend é servido pela mesma origem da API |
| `DataCore:BaseUrl` | vazio | Raiz do DataCore, sem `/api`. Preenchida, liga o `IDataCoreClient` |
| `DataCore:CacheMinutes` | `10` | Cache da lista de usuários do DataCore. `0` desliga |
| `SGId:Session:CookieDomain` | vazio | Vazio prende a sessão ao host. `.t2mlab.com` compartilha a sessão entre sistemas ([como](Referencia/Sessao-compartilhada.md)) |
| `SGId:Session:CookieName` | `t2m_sso` | Nome do cookie de sessão. Igual em todos os sistemas |
| `SGId:Session:Secure` | `true` | Cookie só em HTTPS. `false` só na máquina local com `http` |
| `SGId:Session:HttpOnly` | `true` | Esconde a sessão do JavaScript. Só muda na transição DEC-048 |
| `SGId:ClockSkewSeconds` | `30` | Tolerância de relógio na expiração do token, de 0 a 300 |

Em variável de ambiente, `:` vira `__`: `SGId__ClientSecret`, `Cors__AllowedOrigins__0`.

### Onde guardar

| Valor | `appsettings.json` | `appsettings.{Ambiente}.json` | Cofre |
|---|:---:|:---:|:---:|
| `ClientSecret` | | | ✅ |
| `ClientId`, `PublicKey`, URLs, origens | | ✅ | ✅ |

Deixe as chaves com valor vazio no `appsettings.json`: elas documentam o que o sistema
precisa. Na sua máquina:

```bash
dotnet user-secrets set "SGId:ClientSecret" "<valor>" --project src/MeuSistema.Api
```

## Frontend

| Variável | O que é |
|---|---|
| `VITE_API_BASE_URL` | Origem da API do próprio sistema, ex. `https://api-meusistema-dev.t2mlab.com`. Vazio (`""`) usa caminhos relativos |

É a única. ClientId, secret e URLs do SGId ficam na API. Se a variável não existir, o
pacote recusa iniciar: costuma ser `.env` esquecido.

## Valores por ambiente

| Chave | dev | hml | prod |
|---|---|---|---|
| `SGId:ApiBaseUrl` | `https://apisd.t2mlab.com/api.sgid-dev` | a confirmar | a confirmar |
| `SGId:LoginUrl` | `https://sgid-dev.t2mlab.com` | a confirmar | a confirmar |
| `DataCore:BaseUrl` | `https://apisd.t2mlab.com/api.datacore-dev` | a confirmar | a confirmar |
| `SGId:PublicKey` | pedir ao admin do SGId | pedir | pedir |

`ClientId` e `ClientSecret` mudam a cada ambiente
([por quê](Cadastro-no-SGId.md#6-levar-o-cadastro-para-outro-ambiente)).

## Nomes antigos

Na série 1.x os pacotes ainda aceitam os nomes antigos, com um aviso no log para cada um. A
2.0 deixa de aceitar.

| Antigo | Novo |
|---|---|
| `JwtSettings:SystemId`, `JwtSettings:SistemaId` | `SGId:ClientId` |
| `JwtSettings:PublicKey` | `SGId:PublicKey` |
| `DataCore:ClientSecret` | `SGId:ClientSecret` |
| `DataCore:TokenUrl`, `SGId:TokenExchangeUrl` | `SGId:ApiBaseUrl` (só a raiz) |
| `Session:CookieName`, `Session:CookieDomain` | `SGId:Session:CookieName`, `CookieDomain` |
| `Session:SecureCookie`, `Session:HttpOnlyCookie` | `SGId:Session:Secure`, `HttpOnly` |

Não são mais lidos e podem ser apagados: `JwtSettings:Issuer`, `JwtSettings:Audience`,
`JwtSettings:ClientId`, `AppSettings:SistemaId`, `DataCore:ClientId`,
`DataCore:UsuariosPath`, `DataCore:UsersPath`, `DataCore:ClientesPath`.

## Regras para chaves novas

- Configuração do SGId ou do DataCore só entra pelo pacote. Se faltar algo, mude o pacote.
- Configuração do sistema fica numa seção com o nome do assunto (`DataCoreSync`, `Email`),
  nunca em `AppSettings`.
- PascalCase; unidade no nome (`CacheMinutes`); URL absoluta sem barra no fim.

## Instalação pelo feed

Os pacotes ficam no **Azure Artifacts** da organização `t2m-lab`.

> O feed ainda não foi criado. `<feed>` abaixo é o nome que ele receber.

### .NET

`nuget.config` na raiz do repositório:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
    <add key="t2m" value="https://pkgs.dev.azure.com/t2m-lab/T2M%20-%20Projetos/_packaging/<feed>/nuget/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
    <packageSource key="t2m"><package pattern="T2M.*" /></packageSource>
  </packageSourceMapping>
</configuration>
```

- Visual Studio autentica sozinho. Na linha de comando, instale o
  [Azure Artifacts Credential Provider](https://github.com/microsoft/artifacts-credprovider)
  e rode `dotnet restore --interactive` uma vez.
- No pipeline, antes do restore: `- task: NuGetAuthenticate@1`.

Instale só `T2M.SGId` no projeto da API. Ele traz os demais. Num projeto de
infraestrutura que só precisa de `IDataCoreClient`, `T2M.SGId.Client` basta.

O pacote já declara `using` global de `T2M.SGId.Authentication`, `T2M.SGId.Login` e
`T2M.SGId.Client`. Para desligar, `<T2MSGIdGlobalUsings>false</T2MSGIdGlobalUsings>` no
`.csproj`.

### npm

`.npmrc` ao lado do `package.json`:

```ini
@t2m:registry=https://pkgs.dev.azure.com/t2m-lab/T2M%20-%20Projetos/_packaging/<feed>/npm/registry/
always-auth=true
```

- Windows: `npx vsts-npm-auth -config .npmrc` grava a credencial fora do repositório.
- No pipeline: `- task: npmAuthenticate@0` com `workingFile: .npmrc`.
- Nunca coloque o token no `.npmrc` do repositório.

### Antes do feed existir

```bash
dotnet pack Libs/dotnet/T2M.SGId.sln -c Release -o Libs/dotnet/artifacts
```

```bash
cd Libs/node/sgid-auth && npm pack
```

Aponte o `nuget.config` para a pasta `artifacts` e instale o `.tgz` com
`npm install <caminho>/t2m-sgid-auth-<versão>.tgz`. Ao gerar de novo com a mesma versão,
limpe o cache (`dotnet nuget locals all --clear`).
