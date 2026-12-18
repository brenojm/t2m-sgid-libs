import { deleteCookie, randomState, readCookie, safeStorage, writeCookie } from './browser.js';
import {
  SgidApiError,
  SgidLoginError,
  defaultFetch,
  defaultRedirect,
  requireConfig,
  resolveUrl,
  send,
  trimTrailingSlash,
} from './http.js';
import { decodeToken, isTokenAlive, userFromClaims } from './token.js';
import type { LegacySgidAuth, LegacySgidAuthConfig, SgidRequestInit, SgidUser } from './types.js';

const STATE_KEY = 'oauth_state';
const ONE_DAY_MS = 24 * 60 * 60 * 1000;

/**
 * Login concluído no navegador, como SGA, SSR e DataCore fazem hoje.
 *
 * Existe para migrar esses sistemas sem mudar o comportamento. O `clientSecret` fica no
 * bundle e o token fica em cookie legível por script; o modo servidor não tem nenhum dos
 * dois problemas e é o destino.
 */
export function createLegacyAuth<TUser extends SgidUser = SgidUser>(
  config: LegacySgidAuthConfig,
): LegacySgidAuth<TUser> {
  const clientId = requireConfig(config.clientId, 'clientId');
  const clientSecret = requireConfig(config.clientSecret, 'clientSecret');
  const loginUrl = requireConfig(config.loginUrl, 'loginUrl');
  const tokenUrl = requireConfig(config.tokenUrl, 'tokenUrl');
  const apiBaseUrl = trimTrailingSlash(config.apiBaseUrl?.trim() ?? '');
  const cookieName = config.cookieName ?? 'authToken';
  const scope = { domain: config.cookieDomain?.trim() || undefined };
  const fetchFn = config.fetch ?? defaultFetch();
  const redirect = config.redirect ?? defaultRedirect;

  const clearSession = () => {
    deleteCookie(cookieName, scope);
    safeStorage()?.removeItem(STATE_KEY);
  };

  /** Token do cookie, se ainda vale. Token vencido ou ilegível é apagado. */
  const getToken = (): string | null => {
    const token = readCookie(cookieName);
    if (!token) return null;

    if (!isTokenAlive(decodeToken(token))) {
      deleteCookie(cookieName, scope);
      return null;
    }

    return token;
  };

  return {
    mode: 'legacy',

    getToken,

    async getUser() {
      const token = getToken();
      const claims = token ? decodeToken(token) : null;

      return claims ? (userFromClaims(claims, clientId) as unknown as TUser) : null;
    },

    signIn() {
      const state = randomState();
      safeStorage()?.setItem(STATE_KEY, state);

      const url = new URL(loginUrl);
      url.searchParams.set('client_id', clientId);
      url.searchParams.set('state', state);
      url.searchParams.set('response_type', 'code');

      redirect(url.toString());
    },

    async completeLogin(search = window.location.search) {
      const params = new URLSearchParams(search);
      const code = params.get('code');
      const state = params.get('state');
      const expected = safeStorage()?.getItem(STATE_KEY) ?? null;

      // De uso único, qualquer que seja o desfecho.
      safeStorage()?.removeItem(STATE_KEY);

      if (!code) throw new SgidLoginError('A URL de retorno do SGId veio sem código.');

      if (!state || !expected || state !== expected) {
        throw new SgidLoginError('Sessão de login inválida ou expirada. Tente novamente.');
      }

      let token: string | undefined;

      try {
        const response = await send<{ accessToken?: string }>(
          fetchFn,
          tokenUrl,
          { method: 'POST', body: { clientId, clientSecret, accessCode: code } },
          {},
        );
        token = response?.accessToken;
      } catch (error) {
        throw new SgidLoginError('Não foi possível concluir a autenticação. Tente novamente.', {
          cause: error,
        });
      }

      const claims = token ? decodeToken(token) : null;

      if (!token || !isTokenAlive(claims)) {
        throw new SgidLoginError('O SGId não devolveu um token utilizável.');
      }

      // O cookie vence junto com o token, nunca depois.
      const expires = claims?.exp ? new Date(claims.exp * 1000) : new Date(Date.now() + ONE_DAY_MS);
      writeCookie(cookieName, token, expires, scope);
    },

    async signOut() {
      clearSession();
    },

    async request<T>(path: string, init: SgidRequestInit = {}): Promise<T> {
      const token = getToken();

      try {
        return await send<T>(fetchFn, resolveUrl(apiBaseUrl, path), init, {
          headers: token ? { Authorization: `Bearer ${token}` } : undefined,
        });
      } catch (error) {
        // A API recusou o token: a sessão local não vale mais.
        if (error instanceof SgidApiError && error.status === 401) clearSession();
        throw error;
      }
    },
  };
}
