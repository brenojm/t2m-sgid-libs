import type { SgidAuth } from './types.js';

/** O mínimo de uma instância do axios que {@link withSgid} usa. Evita depender do axios. */
export interface AxiosLikeInstance {
  defaults: { withCredentials?: boolean };
  interceptors: {
    request: { use(onFulfilled: (config: any) => any): unknown };
    response: { use(onFulfilled: (response: any) => any, onRejected: (error: any) => any): unknown };
  };
  request(config: any): Promise<any>;
}

export interface WithSgidOptions {
  /** Chamado quando a API responde 401: a sessão acabou. */
  onUnauthorized?: () => void;
}

const SAFE_METHODS = ['get', 'head', 'options'];

/**
 * Faz uma instância do axios falar com a API do próprio sistema autenticada.
 *
 * - Modo servidor: envia o cookie de sessão e o token antiforgery nas alterações; se a
 *   API recusar o token, busca outro e repete uma vez.
 * - Modo legado: envia o token no header `Authorization`.
 *
 * @example
 * export const api = withSgid(axios.create({ baseURL: import.meta.env.VITE_API_BASE_URL }), sgid);
 */
export function withSgid<T extends AxiosLikeInstance>(instance: T, auth: SgidAuth, options: WithSgidOptions = {}): T {
  if (auth.mode === 'server') instance.defaults.withCredentials = true;

  instance.interceptors.request.use(async (config) => {
    config.headers ??= {};

    if ('getToken' in auth && typeof auth.getToken === 'function') {
      const token = (auth.getToken as () => string | null)();
      if (token) setHeader(config.headers, 'Authorization', `Bearer ${token}`);
    } else if ('antiforgeryHeaders' in auth && !SAFE_METHODS.includes(String(config.method ?? 'get').toLowerCase())) {
      const headers = await (auth.antiforgeryHeaders as () => Promise<Record<string, string>>)();
      for (const [name, value] of Object.entries(headers)) setHeader(config.headers, name, value);
    }

    return config;
  });

  instance.interceptors.response.use(
    (response) => response,
    async (error) => {
      const config = error?.config;
      const response = error?.response;

      if (
        config &&
        !config._sgidRetry &&
        response?.status === 400 &&
        response.data?.tipo === 'Antiforgery' &&
        'resetAntiforgery' in auth
      ) {
        config._sgidRetry = true;
        (auth.resetAntiforgery as () => void)();
        return instance.request(config);
      }

      if (response?.status === 401) options.onUnauthorized?.();

      return Promise.reject(error);
    },
  );

  return instance;
}

/** Os headers do axios 1.x são um objeto com `set`; em versões antigas, um objeto comum. */
function setHeader(headers: any, name: string, value: string): void {
  if (typeof headers.set === 'function') headers.set(name, value);
  else headers[name] = value;
}
