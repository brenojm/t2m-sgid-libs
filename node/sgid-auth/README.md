# @t2m/sgid-auth

Login do SGId para os frontends da T2M.

O pacote cuida da sessão, das roles, da guarda de rota e da página de callback. Ele não tem
componentes visuais nem depende de MUI, Bootstrap, axios ou React Router: a aplicação
fornece as telas e a navegação.

## Dois modos

| | `server` (recomendado) | `legacy` |
|---|---|---|
| Quem troca o código pelo token | A API do sistema (`T2M.SGId.Login`) | O navegador |
| Onde fica a sessão | Cookie `HttpOnly`, invisível ao JavaScript | Cookie `authToken`, lido pelo JavaScript |
| Segredo no bundle | Nenhum | `clientSecret` |
| Como a API é chamada | Cookie + token antiforgery | Header `Authorization: Bearer` |

O modo `legacy` existe para migrar SGA, SSR, DataCore e SCA sem mudar o comportamento.

## Instalação

```bash
npm install @t2m/sgid-auth
```

Requer React 18 ou mais novo para os componentes de `@t2m/sgid-auth/react`. O núcleo
funciona sem React.

## Modo servidor

```ts
// src/auth.ts
import { createSgidAuth } from '@t2m/sgid-auth';

export const auth = createSgidAuth({
  mode: 'server',
  apiBaseUrl: import.meta.env.VITE_API_BASE_URL,
});
```

`VITE_API_BASE_URL` é a única variável necessária.

## Modo legado

```ts
export const auth = createSgidAuth({
  mode: 'legacy',
  clientId: import.meta.env.VITE_SGID_CLIENT_ID,
  clientSecret: import.meta.env.VITE_SGID_CLIENT_SECRET,
  loginUrl: import.meta.env.VITE_SGID_LOGIN_URL,
  tokenUrl: import.meta.env.VITE_SGID_TOKEN_URL,
  apiBaseUrl: import.meta.env.VITE_API_BASE_URL,
  cookieDomain: import.meta.env.VITE_SGID_COOKIE_DOMAIN, // opcional
});
```

## React

```tsx
// src/main.tsx
import { SgidAuthProvider } from '@t2m/sgid-auth/react';
import { auth } from './auth';

<BrowserRouter>
  <SgidAuthProvider auth={auth}>
    <App />
  </SgidAuthProvider>
</BrowserRouter>
```

```tsx
// src/routes/AppRoutes.tsx
import { Navigate, Route, Routes, useNavigate } from 'react-router-dom';
import { RequireAuth, SgidCallback } from '@t2m/sgid-auth/react';

function CallbackPage() {
  const navigate = useNavigate();

  return (
    <SgidCallback
      onSuccess={() => navigate('/', { replace: true })}
      onError={() => navigate('/auth/error', { replace: true })}
    >
      <p>Finalizando seu acesso…</p>
    </SgidCallback>
  );
}

const guard = {
  fallback: <p>Verificando seu acesso…</p>,
  unauthorized: <Navigate to="/unauthorized" replace />,
  error: <Navigate to="/auth/error" replace />,
};

export function AppRoutes() {
  return (
    <Routes>
      {/* Públicas: neste ponto ainda não existe sessão */}
      <Route path="/callback" element={<CallbackPage />} />
      <Route path="/auth/error" element={<AuthErrorPage />} />
      <Route path="/unauthorized" element={<UnauthorizedPage />} />

      <Route path="/" element={<RequireAuth {...guard}><Home /></RequireAuth>} />
      <Route
        path="/admin"
        element={<RequireAuth roles="MEUSISTEMA_ADMIN" {...guard}><Admin /></RequireAuth>}
      />
    </Routes>
  );
}
```

```tsx
// Em qualquer componente
const { status, user, hasRole, signOut } = useSgidAuth();
```

### `RequireAuth`

| Situação | O que aparece |
|---|---|
| Verificando a sessão, ou indo para o SGId | `fallback` |
| Autenticado, com a role (ou sem `roles`) | `children` |
| Autenticado, sem a role | `unauthorized` |
| A verificação falhou, ou voltou do SGId ainda sem sessão | `error` |

Sem sessão, o usuário é enviado ao SGId. Se ele volta ainda sem sessão em menos de 60
segundos, o componente mostra `error` em vez de redirecionar de novo, o que evita o laço
quando algo falha no caminho. Depois desse tempo a trava vence: quem abandonou a tela de
login e volta mais tarde é levado ao SGId normalmente. Uma falha no `SgidCallback` renova a
trava, para o erro aparecer na hora.

Depois de `signOut`, não navegue por conta própria: a guarda já leva ao SGId, e uma
navegação da aplicação cancelaria esse redirecionamento.

`roles` aceita uma role ou várias; possuir qualquer uma basta.

A guarda é de navegação. Quem decide o acesso é a API.

## Chamando a API

```ts
const itens = await auth.request<Item[]>('/api/itens');
await auth.request('/api/itens', { method: 'POST', body: { nome: 'Novo' } });
```

- No modo servidor, a chamada envia o cookie, e as operações que alteram estado levam o
  token antiforgery. Se a API recusar o token, o pacote busca outro e repete uma vez.
- No modo legado, a chamada leva o header `Authorization`.
- Status de erro vira `SgidApiError`, com `status` e `body` no contrato de erro da T2M.

### Com axios

```ts
// Modo legado
api.interceptors.request.use((config) => {
  const token = auth.getToken();
  if (token) config.headers.Authorization = `Bearer ${token}`;
  return config;
});

// Modo servidor
const api = axios.create({ baseURL, withCredentials: true });
api.interceptors.request.use(async (config) => {
  if (!['get', 'head'].includes(config.method ?? 'get')) {
    Object.assign(config.headers, await auth.antiforgeryHeaders());
  }
  return config;
});
```

## Sem React

```ts
const user = await auth.getUser();   // null quando não há sessão
if (!user) auth.signIn();

// Na rota /callback
await auth.completeLogin();

await auth.signOut();
```

## Utilitários

```ts
import { hasAnyRole, extractRoles, decodeToken } from '@t2m/sgid-auth';
```

`decodeToken` não confere a assinatura. Use só para exibição.

## O que mudou em relação ao código copiado do SGA

- **`state` conferido.** O callback compara o `state` da URL com o guardado. Antes só
  verificava se ele existia.
- **Sem PKCE.** O `code_challenge` era enviado e nunca conferido na troca. Os parâmetros
  saíram do redirecionamento.
- **Cookie vence com o token.** Antes durava um dia fixo.
- **`SameSite=Lax` e `Secure`** no cookie, em páginas `https`.
- **401 da API encerra a sessão local**, em vez de deixar um token recusado no cookie.

## Diagnóstico

| Sintoma | Causa provável |
|---|---|
| Modo servidor: `/me` responde 401 logo depois do callback | Frontend em `http` e API em `https`, ou CORS da API sem credenciais |
| Volta do SGId e cai na tela de erro | A URL de retorno cadastrada no SGId não é `{frontend}/callback` |
| "Sessão de login inválida ou expirada" | O login começou em outra aba, ou o `state` já foi usado |
| Tudo aparece como "sem permissão" | A role não está cadastrada no SGId, ou o `clientId` não é o do sistema |
