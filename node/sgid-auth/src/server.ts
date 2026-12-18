import {
  SgidApiError,
  SgidLoginError,
  defaultFetch,
  defaultRedirect,
  isMutation,
  resolveUrl,
  send,
  trimTrailingSlash,
} from './http.js';
import type { ServerSgidAuth, ServerSgidAuthConfig, SgidRequestInit, SgidUser } from './types.js';

interface AntiforgeryToken {
  token: string;
  headerName: string;
}

/**
 * Login concluído no servidor (`T2M.SGId.Login` na API).
 *
 * O frontend não vê token nem segredo: só redireciona, repassa o código e pergunta à API
 * quem é o usuário. A sessão viaja em cookie `HttpOnly`.
 */
export function createServerAuth<TUser extends SgidUser = SgidUser>(
  config: ServerSgidAuthConfig,
): ServerSgidAuth<TUser> {
  // Vazio vale: o frontend é servido na mesma origem da API (proxy reverso).
  if (typeof config.apiBaseUrl !== 'string') {
    throw new Error("@t2m/sgid-auth: 'apiBaseUrl' não foi informado.");
  }
  const apiBaseUrl = trimTrailingSlash(config.apiBaseUrl.trim());
  const prefix = trimTrailingSlash(config.routePrefix ?? '/api/auth');
  const antiforgeryPath = config.antiforgeryTokenPath ?? '/api/antiforgery/token';
  const fetchFn = config.fetch ?? defaultFetch();
  const redirect = config.redirect ?? defaultRedirect;

  let antiforgery: Promise<AntiforgeryToken> | null = null;

  const call = <T>(path: string, init: SgidRequestInit, headers?: Record<string, string>) =>
    send<T>(fetchFn, resolveUrl(apiBaseUrl, path), init, { headers, credentials: 'include' });

  const antiforgeryHeaders = async (): Promise<Record<string, string>> => {
    // A promessa fica em cache: chamadas simultâneas pedem o token uma vez só.
    antiforgery ??= call<AntiforgeryToken>(antiforgeryPath, {}).catch((error: unknown) => {
      antiforgery = null;
      throw error;
    });

    const { token, headerName } = await antiforgery;
    return { [headerName]: token };
  };

  const resetAntiforgery = () => {
    antiforgery = null;
  };

  const request = async <T>(path: string, init: SgidRequestInit = {}): Promise<T> => {
    const protect = init.antiforgery ?? isMutation(init.method);
    if (!protect) return call<T>(path, init);

    try {
      return await call<T>(path, init, await antiforgeryHeaders());
    } catch (error) {
      // Token vencido ou reciclado pelo servidor: busca outro e tenta uma única vez.
      if (error instanceof SgidApiError && error.status === 400 && error.body?.tipo === 'Antiforgery') {
        resetAntiforgery();
        return call<T>(path, init, await antiforgeryHeaders());
      }
      throw error;
    }
  };

  return {
    mode: 'server',

    async getUser() {
      try {
        return await call<TUser>(`${prefix}/me`, {});
      } catch (error) {
        // 401 é o caso normal de quem ainda não entrou; o resto é falha de verdade.
        if (error instanceof SgidApiError && error.status === 401) return null;
        throw error;
      }
    },

    signIn() {
      redirect(`${apiBaseUrl}${prefix}/login`);
    },

    async completeLogin(search = window.location.search) {
      const params = new URLSearchParams(search);
      const code = params.get('code');
      const state = params.get('state');

      if (!code || !state) {
        throw new SgidLoginError('A URL de retorno do SGId veio sem código ou sem state.');
      }

      // Rota anônima: ainda não existe sessão, logo não há token antiforgery a enviar.
      await call<void>(`${prefix}/callback`, { method: 'POST', body: { code, state } });
      resetAntiforgery();
    },

    async signOut() {
      await request<void>(`${prefix}/logout`, { method: 'POST' });
      resetAntiforgery();
    },

    request,
    antiforgeryHeaders,
    resetAntiforgery,
  };
}
