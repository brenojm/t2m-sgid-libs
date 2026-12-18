# Desenvolvimento local

Na sua máquina, o SGId de dev não serve: ele sempre devolve o navegador para a URL de
retorno cadastrada, que não é `localhost`. Use o **SGId falso**, que fica em
`Libs/tools/fake-sgid`.

## O SGId falso

Um servidor Node sem dependências, na porta 5300, que imita:

- a tela de login (lista de usuários de teste, sem senha);
- a troca do código (`/api/Colaborador/login/getToken`);
- o token de sistema (`/api/token`);
- as rotas de integração do DataCore (sob `/datacore/...`) e do SGId.

Os tokens têm o mesmo formato dos reais: RS256, claim `Sistemas`, 1 hora.

```bash
node Libs/tools/fake-sgid/server.mjs
```

Na primeira vez ele gera um par de chaves em `.keys/` (fora do git). A chave pública, para
`SGId:PublicKey`, fica em `.keys/public.b64`.

## Cadastrando o seu sistema

Acrescente em `config.json`, em `clients`:

```json
"meusistema": {
  "name": "MEUSISTEMA",
  "id": "<um GUID qualquer>",
  "secret": "<um valor qualquer>",
  "returnUrl": "http://meusistema.t2m.localhost:5173/callback",
  "grants": { "DATACORE": ["DATACORE_SYS_USUARIOS_READ"] }
}
```

E dê roles aos usuários de teste, em `users.<nome>.roles`:

```json
"MEUSISTEMA": ["MEUSISTEMA_COLABORADOR", "MEUSISTEMA_ADMIN"]
```

Reinicie o servidor depois de editar.

## Endereços

Use subdomínios de `t2m.localhost`. O navegador resolve `*.localhost` sozinho, sem mexer
no arquivo `hosts`, e um cookie com `domain=t2m.localhost` é compartilhado entre eles. É o
mesmo comportamento de `.t2mlab.com` em dev, o que permite testar a sessão compartilhada.

| Peça | Endereço |
|---|---|
| SGId falso (navegador) | `http://sgid.t2m.localhost:5300` |
| Frontend | `http://meusistema.t2m.localhost:5173` |
| API | `http://api-meusistema.t2m.localhost:<porta>` |

> O .NET no Windows não resolve `*.localhost`. Na configuração da API, aponte
> `SGId:ApiBaseUrl` e `DataCore:BaseUrl` para `http://localhost:5300`. Só o navegador usa
> os subdomínios.

Configuração da API para esse cenário:

```json
{
  "SGId": {
    "ApiBaseUrl": "http://localhost:5300",
    "LoginUrl": "http://sgid.t2m.localhost:5300/",
    "Session": { "CookieDomain": "t2m.localhost", "Secure": false }
  },
  "DataCore": { "BaseUrl": "http://localhost:5300/datacore" }
}
```

`Secure: false` é necessário porque tudo roda em `http`. Nunca use em ambiente publicado.

Nenhum servidor precisa de configuração de host: o Vite aceita subdomínios de
`.localhost` por padrão, e a API pode escutar em `http://localhost:<porta>`, porque o
navegador manda `api-meusistema.t2m.localhost` para o mesmo `127.0.0.1`.

## Ferramentas de teste

| Rota | Para quê |
|---|---|
| `GET /__stats` | Quantas vezes a tela de login abriu e quantos códigos foram trocados. Prova que o segundo sistema **não** voltou ao SGId |
| `POST /__stats/reset` | Zera os contadores |
| `POST /__fail` com `{ "exchange": 500 }` | Faz a próxima troca de código falhar com esse status, para testar a tela de erro |
| `/authorize?client_id=…&state=…&user=ana&ttl=60` | Login direto com um usuário e um token de 60 s, para testar a expiração |

## Teste com dois sistemas

`_teste-local-sgid/` tem a Intranet e o SGA migrados e um `subir.sh` que sobe cada peça
com a configuração certa. Veja o `LEIA-ME.md` da pasta.
