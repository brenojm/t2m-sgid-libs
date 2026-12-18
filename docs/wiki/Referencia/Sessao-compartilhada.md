# Sessão compartilhada entre sistemas

Com a sessão compartilhada, quem entrou num sistema T2M abre outro já logado, sem passar
pelo SGId de novo, e sair de um encerra a sessão em todos.

## Como funciona

Todos os sistemas gravam **o mesmo cookie** no **domínio-pai** (`.t2mlab.com`). O token
dentro dele traz as roles do usuário em todos os sistemas, e cada API pega só as suas
(pelo `ClientId`). Como todas validam com a mesma chave pública do SGId, o token emitido
para um sistema serve para os outros.

## Configuração (destino)

Em **todas** as APIs que compartilham a sessão:

```json
{
  "SGId": {
    "Session": {
      "CookieName": "t2m_sso",
      "CookieDomain": ".t2mlab.com",
      "Secure": true,
      "HttpOnly": true
    }
  }
}
```

Os quatro valores precisam ser **iguais** em todos. Um sistema com outro nome de cookie
simplesmente não enxerga a sessão; um com outro domínio grava uma segunda cópia, e o
logout deixa de valer para todos.

Requisitos:

- Frontends e APIs sob `t2mlab.com`. O cookie é `SameSite=Lax`, e o navegador só o envia
  dentro do mesmo site.
- Todos em HTTPS (`Secure`).
- Todos no modo `server` do frontend.

## Transição: sistemas ainda no modo legado (DEC-048)

Enquanto parte dos sistemas lê o token pelo JavaScript (cookie `authToken`, header
`Bearer`), os sistemas já migrados podem gravar o cookie no formato que eles entendem:

```json
{
  "SGId": {
    "Session": {
      "CookieName": "authToken",
      "CookieDomain": ".t2mlab.com",
      "HttpOnly": false
    }
  }
}
```

E no frontend legado, `VITE_SGID_COOKIE_DOMAIN=.t2mlab.com`.

| | Destino (`t2m_sso`) | Transição (`authToken`) |
|---|---|---|
| Token visível ao JavaScript | não | **sim**: um XSS em qualquer sistema T2M lê a sessão de todos |
| Funciona com sistemas legados | não | sim |
| Antiforgery necessário | sim | sim nos migrados (o cookie também é enviado sozinho) |

Trate a transição como provisória: quando o último sistema legado migrar, troque todos
para `t2m_sso` com `HttpOnly: true` no mesmo deploy. Os usuários precisarão entrar de novo
uma vez.

## O que foi verificado

Os dois arranjos foram testados localmente com a Intranet e o SGA (`_teste-local-sgid/`):

| Verificação | Destino | Transição |
|---|:---:|:---:|
| Login num sistema abre o outro sem voltar ao SGId | ✅ SGA → Intranet | ✅ nos dois sentidos |
| Sair de um derruba a sessão no outro | ✅ Intranet → SGA | ✅ SGA → Intranet |
| Usuário sem role no segundo sistema vê "sem permissão", sem laço | ✅ | |
| Token vencido volta ao SGId uma única vez | ✅ | |

Ainda não foi testado em dev com o SGId real.

## Cuidados

- O token vale 1 hora para todos os sistemas. Ao vencer, o primeiro sistema que o usuário
  usar refaz o login, e os outros aproveitam o token novo.
- Mudança de role só aparece no próximo token.
- O cookie antiforgery (`XSRF-TOKEN`) é de cada sistema; não o compartilhe.
- Para **não** compartilhar a sessão, deixe `CookieDomain` vazio: o cookie fica preso ao
  host da API.
