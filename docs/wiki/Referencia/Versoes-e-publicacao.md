# Versões e publicação

## Política de versões

Os pacotes seguem [versionamento semântico](https://semver.org/lang/pt-BR/):

| Muda | Quando | Exemplo |
|---|---|---|
| Patch (`1.0.x`) | Correção sem mudança de uso | Mensagem de erro, bug na trava de redirecionamento |
| Minor (`1.x.0`) | Algo novo, compatível | Novo método no `IDataCoreClient`, nova opção |
| Major (`x.0.0`) | Quebra quem usa | Remoção de chave antiga, mudança de rota |

- Os pacotes .NET (`T2M.SGId` e os três que ele traz) têm **sempre a mesma versão**, definida em
  `dotnet/Directory.Build.props`.
- O pacote npm tem versão própria, em `node/sgid-auth/package.json`.
- Antes da 1.0, qualquer versão pode quebrar.

### Chaves antigas

A série **1.x** aceita os nomes antigos de configuração, com aviso no log. A **2.0** remove.
Antes da 2.0, todos os sistemas precisam estar sem avisos.

## Estrutura do repositório

```text
Libs/
├── docs/
│   ├── wiki/                  esta wiki
│   └── 01-configuracao-e-divergencias.md
├── dotnet/
│   ├── T2M.SGId.sln
│   ├── Directory.Build.props  versão dos pacotes .NET
│   ├── src/                   T2M.SGId (AddSGId/UseSGId), Authentication, Login, Client
│   └── tests/
├── node/sgid-auth/            @t2m/sgid-auth
└── tools/fake-sgid/           SGId falso para desenvolvimento
```

## Rodando os testes

```bash
dotnet test dotnet/T2M.SGId.sln
```

```bash
cd node/sgid-auth && npm ci && npm run typecheck && npm test
```

## Publicando uma versão

1. Suba a versão (`Directory.Build.props` ou `package.json`).
2. Acrescente a mudança no histórico abaixo.
3. Abra o pull request. O pipeline roda os testes.
4. Depois do merge, crie a tag (`dotnet-v1.2.0` ou `npm-v1.2.0`). O pipeline publica no
   feed.

> O pipeline de publicação ainda não existe. Até lá, `dotnet pack` e `npm pack` geram os
> pacotes localmente ([Configuração](../Configuracao.md#antes-do-feed-existir)).

Nunca publique duas vezes a mesma versão com conteúdo diferente: o feed recusa, e os
caches das máquinas guardariam a primeira.

## Contribuindo

- Mudança de contrato (nome de chave, rota, formato de resposta, comportamento padrão)
  começa por uma discussão em `docs/01-configuracao-e-divergencias.md`.
- Todo comportamento novo vem com teste.
- Atualize a página da wiki correspondente no mesmo pull request.
- Regra específica de um sistema (roles, policies, claims próprias) não entra nos pacotes:
  use os ganchos (`OnUserResolved`, `CurrentUserResponse`).

## Histórico

### 0.3.0 (.NET e npm)

Integração simplificada: o padrão passa a ser uma chamada de cada lado.

- Pacote `T2M.SGId` com `AddSGId` e `UseSGId`: login, CORS de `Cors:AllowedOrigins`,
  antiforgery global, DataCore quando configurado e aviso de cookie inseguro.
- npm: `mode` opcional (`server` é o padrão), telas padrão de carregando, sem permissão e
  erro (trocáveis em `screens`), volta para a página em que o usuário estava, `withSgid`
  para axios e `SgidAuthMockProvider` para testes.

### npm 0.2.2

- A trava contra laço de redirecionamento vence em 60 s. Quem abandona a tela de login e
  volta depois vai ao SGId normalmente.
- `SgidCallback` renova a trava ao falhar, para a tela de erro aparecer na hora.

### .NET 0.2.0 e npm até 0.2.1

Ajustes feitos durante o teste local na Intranet e no SGA, nos dois arranjos de sessão
compartilhada:

- `apiBaseUrl` vazio aceito no modo `server` (frontend e API na mesma origem).
- Token antiforgery buscado de novo quando a API o recusa.

### 0.1.0

- Primeira versão dos quatro pacotes, extraídos da Intranet e do SGA.
