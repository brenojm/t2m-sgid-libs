/** Identidade do usuário autenticado. */
export interface SgidUser {
  /** Nome do colaborador. */
  name: string;
  /** E-mail corporativo: a chave do colaborador entre os sistemas. */
  email: string;
  /** Roles do usuário neste sistema. */
  roles: string[];
}

/**
 * Usuário montado a partir do token, no modo legado. No modo servidor, os campos extras
 * vêm da própria API em `/me` e são descritos pelo tipo genérico `TUser`.
 */
export interface SgidTokenUser extends SgidUser {
  /** Matrícula do colaborador, quando o token a traz. */
  matricula: string | null;
}

/** Situação da sessão no frontend. */
export type SgidAuthStatus = 'loading' | 'authenticated' | 'unauthenticated' | 'failed';

/** Opções de uma chamada à API do próprio sistema. */
export interface SgidRequestInit {
  method?: string;
  /** Objeto comum vira JSON; `FormData`, `Blob` e `string` seguem como estão. */
  body?: unknown;
  headers?: Record<string, string>;
  signal?: AbortSignal;
  /**
   * Modo servidor: envia o token antiforgery. O padrão é `true` para métodos que alteram
   * estado e `false` para `GET` e `HEAD`.
   */
  antiforgery?: boolean;
}

/** Operações comuns aos dois modos de login. */
export interface SgidAuth<TUser extends SgidUser = SgidUser> {
  readonly mode: 'server' | 'legacy';

  /**
   * Usuário da sessão atual, ou `null` quando não há sessão.
   * Lança erro quando a verificação falha por outro motivo.
   */
  getUser(): Promise<TUser | null>;

  /** Envia o navegador ao SGId para autenticar. */
  signIn(): void;

  /**
   * Conclui o login na rota `/callback`.
   * @param search Query da URL de retorno. O padrão é `window.location.search`.
   */
  completeLogin(search?: string): Promise<void>;

  /** Encerra a sessão neste sistema. */
  signOut(): Promise<void>;

  /**
   * Chama a API do próprio sistema já autenticada.
   * @param path Caminho relativo a `apiBaseUrl`, ou uma URL completa.
   */
  request<T = unknown>(path: string, init?: SgidRequestInit): Promise<T>;
}

/** Login concluído no servidor; a sessão fica em cookie `HttpOnly`. */
export interface ServerSgidAuth<TUser extends SgidUser = SgidUser> extends SgidAuth<TUser> {
  readonly mode: 'server';

  /**
   * Header antiforgery para quem usa outro cliente HTTP, como o axios.
   * Devolve algo como `{ 'X-XSRF-TOKEN': '...' }`.
   */
  antiforgeryHeaders(): Promise<Record<string, string>>;

  /** Descarta o token antiforgery em cache; use quando a API o recusar. */
  resetAntiforgery(): void;
}

/** Login concluído no navegador; o token fica em cookie legível por script. */
export interface LegacySgidAuth<TUser extends SgidUser = SgidUser> extends SgidAuth<TUser> {
  readonly mode: 'legacy';

  /** Token válido da sessão, ou `null`. Para o interceptor do axios. */
  getToken(): string | null;
}

interface CommonConfig {
  /** Substitui o `fetch` global. Útil em testes. */
  fetch?: typeof fetch;
  /** Substitui `window.location.assign`. Útil em testes. */
  redirect?: (url: string) => void;
}

/** Configuração do modo servidor. */
export interface ServerSgidAuthConfig extends CommonConfig {
  /** Padrão. Pode ser omitido. */
  mode?: 'server';
  /**
   * Origem da API do próprio sistema, por exemplo `https://api-intranet.t2mlab.com`.
   * Vazio usa caminhos relativos, para frontend e API na mesma origem. Ausente é erro:
   * costuma ser a variável de ambiente esquecida.
   */
  apiBaseUrl: string;
  /** Prefixo das rotas de login na API. Padrão `/api/auth`. */
  routePrefix?: string;
  /** Rota do token antiforgery. Padrão `/api/antiforgery/token`. */
  antiforgeryTokenPath?: string;
}

/** Configuração do modo legado. */
export interface LegacySgidAuthConfig extends CommonConfig {
  mode: 'legacy';
  /** Client ID do sistema no SGId. */
  clientId: string;
  /** Client Secret do sistema. Fica visível no bundle: é a limitação deste modo. */
  clientSecret: string;
  /** Frontend do SGId. */
  loginUrl: string;
  /** Endpoint do SGId que troca o código pelo token. */
  tokenUrl: string;
  /** Origem da API do próprio sistema, usada por `request`. */
  apiBaseUrl?: string;
  /** Nome do cookie do token. Padrão `authToken`. */
  cookieName?: string;
  /** Domínio do cookie. Vazio prende ao host; `.t2mlab.com` compartilha a sessão. */
  cookieDomain?: string;
}

export type SgidAuthConfig = ServerSgidAuthConfig | LegacySgidAuthConfig;
