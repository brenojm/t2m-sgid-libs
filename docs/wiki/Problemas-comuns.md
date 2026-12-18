# Problemas comuns

## A API não sobe

A mensagem diz o que falta.

| Mensagem | Causa |
|---|---|
| `'SGId:X' não está configurado` | Falta a chave. Em variável de ambiente: `SGId__X` |
| `'SGId:PublicKey' não é uma chave pública RSA válida` | Chave pela metade, chave privada ou certificado |
| `'SGId:ClientId' e 'JwtSettings:SystemId' têm valores diferentes` | Sobrou a chave antiga com outro valor. Apague a antiga |
| `'SGId:ApiBaseUrl' deve ser uma URL http ou https completa` | Faltou `https://` |
| `'SGId:ClockSkewSeconds' deve ficar entre 0 e 300` | Valor fora da faixa |
| `Chame builder.Services.AddSGId(builder.Configuration) antes de app.UseSGId().` | Faltou o `AddSGId` |

## Primeiro passo para 401 e 403: olhar o token

Peça à API para registrar `User.GetSGIdRoles()` temporariamente, ou, no modo legado,
decodifique o cookie `authToken`, e confira:

- a claim `Sistemas` tem uma entrada começando pelo `SGId:ClientId` do sistema?
- as roles nessa entrada são as que o código exige?
- `exp` está no futuro?

## `/api/auth/me` responde 401 logo depois do login

O callback deu 204, mas o cookie não volta. Na aba Rede, a requisição leva `Cookie`?

1. A origem do frontend não está em `Cors:AllowedOrigins` (confira `http`/`https` e porta).
2. `SGId:Session:Secure=true` com a API em `http` (máquina local).
3. Frontend e API em domínios diferentes (ex.: `meusistema.com` e `t2mlab.com`): o
   navegador bloqueia o cookie.
4. Código próprio chamando a API com `fetch` sem `credentials: 'include'`. Use
   `sgid.request` ou `withSgid`.

## 401 em tudo

| Causa | Como confirmar |
|---|---|
| `SGId:PublicKey` de outro ambiente | O token de dev funciona contra a chave de dev? |
| Token vencido, relógio do servidor adiantado | Compare `exp` com a hora do servidor |

## 403 com o login funcionando

| Causa | Como confirmar |
|---|---|
| `SGId:ClientId` não é o do sistema | O prefixo da entrada em `Sistemas` é igual ao `ClientId`? |
| Role não cadastrada no SGId | Ela aparece na tela **Roles** do sistema? |
| Usuário sem a role | Tela **Atribuições**. Depois de atribuir, o usuário entra de novo |
| Role escrita diferente no código | Compare letra a letra, inclusive o prefixo |

## Alteração responde 400 "Antiforgery"

A requisição veio pelo cookie sem o token antiforgery. Use `sgid.request` ou `withSgid`,
que enviam e renovam o token sozinhos. Um `fetch` ou `axios` cru não envia.

## M2M: `SGIdIntegrationException`

| `Failure` | Causa |
|---|---|
| `InvalidCredentials` | `ClientId` ou `ClientSecret` errados (secret regenerado?), ou sistema inativo |
| `Forbidden` | Concessão ausente, URL errada (o DataCore responde 403 para rota inexistente) |
| `Unauthorized` | O provedor usa a chave pública de outro ambiente |
| `Unavailable` | O provedor ou o SGId estão fora do ar |

## Volta do SGId e cai na tela de erro

| Causa | Como confirmar |
|---|---|
| URL de retorno cadastrada não é `{frontend}/callback` | Compare com o cadastro, inclusive `https` e barra final |
| `state` não confere | Login começou em outra aba, ou frontend e API com esquemas diferentes (`http` e `https`) |
| O SGId falhou na troca do código (502) | Log da API |
| Voltou sem sessão em menos de 60 s | É a trava contra laço. Veja a causa real no log da API; depois, "Tentar novamente" |

## Laço entre o sistema e o SGId

O pacote impede o laço. Se acontecer, algo navega por fora dele:

- a aplicação navega depois de `signOut`;
- uma tela chama `signIn` sozinha, sem `RequireAuth`;
- código antigo redireciona para o SGId: procure `VITE_SGID_LOGIN_URL`, `VITE_AUTH_URL`,
  `window.location` com o endereço do SGId.

## Logout não "pega"

| Causa | Como confirmar |
|---|---|
| Duas cópias do cookie, no domínio-pai e no host | Aba Aplicação → Cookies. O pacote apaga as duas; código antigo apagava uma |
| Outro sistema com outro `CookieDomain` regrava o cookie | Todos os sistemas que dividem a sessão usam os mesmos valores de `SGId:Session`? |
| A aplicação navega depois do `signOut` | Remova a navegação |
